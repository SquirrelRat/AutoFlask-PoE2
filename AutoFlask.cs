using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using ExileCore2;
using ExileCore2.PoEMemory.Components;
using ExileCore2.PoEMemory.MemoryObjects;
using ExileCore2.Shared.Enums;
using ExileCore2.Shared.Helpers;
using ExileCore2.Shared.Nodes;
using GameOffsets2;
using ImGuiNET;
using Color = System.Drawing.Color;

namespace AutoFlask;

public class AutoFlask : BaseSettingsPlugin<AutoFlaskSettings>
{
    private readonly Stopwatch _lifeStopwatch = new Stopwatch();
    private readonly Stopwatch _manaStopwatch = new Stopwatch();
    private readonly Stopwatch _logoutStopwatch = new Stopwatch();
    private readonly Stopwatch _tickThrottle = new Stopwatch();
    private readonly Random _random = new Random();
    
    private int _currentLifeJitter = 0;
    private int _currentManaJitter = 0;

    private readonly Dictionary<int, DateTime> _flashTriggers = new Dictionary<int, DateTime>();
    private readonly List<int> _removalBuffer = new List<int>(2);
    private readonly List<string> _debugLog = new List<string>();
    private string _currentBlocker = "None";
    private string _lastLogoutReason = "None";

    private ServerInventory _cachedFlaskInventory;
    private HashSet<string> _activeBuffs = new HashSet<string>();

    private static readonly string[] LifeBuffs = { "flask_effect_life" };
    private static readonly string[] ManaBuffs = { "flask_effect_mana" };
    private static readonly string[] HybridBuffs = { "flask_effect_life", "flask_effect_mana" };

    public override bool Initialise()
    {
        Name = "AutoFlask";
        _lifeStopwatch.Start();
        _manaStopwatch.Start();
        _logoutStopwatch.Start();
        _tickThrottle.Start();
        UpdateJitter();

        Settings.LogoutTest.OnPressed = () => 
        {
            _lastLogoutReason = "Manual Test Button";
            PerformEmergencyLogout();
        };

        return true;
    }

    public override void AreaChange(AreaInstance area)
    {
        _cachedFlaskInventory = null;
    }

    public override void Tick()
    {
        if (!Settings.Enable.Value) { _currentBlocker = "Plugin Disabled"; return; }
        if (_tickThrottle.ElapsedMilliseconds < 16) return;
        _tickThrottle.Restart();

        if (!GameController.IngameState.InGame) { _currentBlocker = "Not In Game"; return; }
        
        var area = GameController.Area?.CurrentArea;
        if (Settings.DisableInTown.Value && area != null && area.IsTown) { _currentBlocker = "In Town"; return; }
        if (Settings.DisableInHideout.Value && area != null && area.IsHideout) { _currentBlocker = "In Hideout"; return; }

        var player = GameController.Player;
        if (player == null) { _currentBlocker = "Player Null"; return; }

        var life = player.GetComponent<Life>();
        if (life == null) { _currentBlocker = "Life Component Null"; return; }
        if (life.CurHP <= 0 || player.IsDead) { _currentBlocker = "Player Dead"; return; }

        if (Settings.EnableLogout.Value)
        {
            var logoutHp = GetVitalPercentage(life.Health);
            if (logoutHp <= Settings.LogoutThreshold.Value)
            {
                _lastLogoutReason = string.Format("Health {0:F1}% below Threshold {1}%", logoutHp, Settings.LogoutThreshold.Value);
                PerformEmergencyLogout();
                return;
            }
        }

        UpdateBuffCache(player);

        if (_activeBuffs.Contains("grace_period")) { _currentBlocker = "Grace Period"; return; }
        if (!Settings.SkipInvulnerabilityCheck.Value && life.Invulnerable) { _currentBlocker = "Invulnerable"; return; }

        _currentBlocker = "None";

        if (Settings.EnableLife.Value) HandleLifeFlask(life);
        if (Settings.EnableMana.Value) HandleManaFlask(life);
    }

    private void UpdateBuffCache(Entity player)
    {
        _activeBuffs.Clear();
        var buffs = player.GetComponent<Buffs>();
        if (buffs == null) return;
        foreach (var buff in buffs.BuffsList)
        {
            if (!string.IsNullOrEmpty(buff.Name))
                _activeBuffs.Add(buff.Name);
        }
    }

    private void PerformEmergencyLogout()
    {
        if (_logoutStopwatch.ElapsedMilliseconds < 5000) return;
        _logoutStopwatch.Restart();

        try
        {
            TcpHelper.DisconnectProcess(GameController.Window.Process.Id);
            LogMessage("Auto-Disconnect: " + _lastLogoutReason, 10, Color.Red);
        }
        catch (Exception ex)
        {
            LogError("Logout Error: " + ex.Message);
        }
    }

    private void HandleLifeFlask(Life life)
    {
        var hp = GetVitalPercentage(life.Health);
        bool isPanic = hp <= Settings.PanicLifeThreshold.Value;
        
        if (!isPanic)
        {
            if (_lifeStopwatch.ElapsedMilliseconds < Settings.LifeFlaskDelay.Value + _currentLifeJitter) return;
            if (hp > Settings.LifeThreshold.Value) return;
            if (IsAnyLifeFlaskActive(0)) return;
        }

        if (CanUseFlask(0, Settings.MinLifeCharges.Value))
        {
            InputHelper.SendInputPress(Settings.LifeHotkey.Value);
            _lifeStopwatch.Restart();
            UpdateJitter();
            TriggerFlash(0);
        }
    }

    private void HandleManaFlask(Life life)
    {
        var mp = GetVitalPercentage(life.Mana);
        bool isPanic = mp <= Settings.PanicManaThreshold.Value;

        if (!isPanic)
        {
            if (_manaStopwatch.ElapsedMilliseconds < Settings.ManaFlaskDelay.Value + _currentManaJitter) return;
            if (mp > Settings.ManaThreshold.Value) return;
            if (IsAnyManaFlaskActive(1)) return;
        }

        if (CanUseFlask(1, Settings.MinManaCharges.Value))
        {
            InputHelper.SendInputPress(Settings.ManaHotkey.Value);
            _manaStopwatch.Restart();
            UpdateJitter();
            TriggerFlash(1);
        }
    }

    private bool IsAnyLifeFlaskActive(int slot)
    {
        if (_activeBuffs.Contains("flask_effect_life")) return true;
        var inventory = GetFlaskInventory();
        var flaskItem = inventory?[slot, 0];
        if (flaskItem?.Item != null && flaskItem.Item.TryGetComponent<Flask>(out var flask))
        {
            return GetFlaskBuffNames(flask).Any(b => _activeBuffs.Contains(b));
        }
        return false;
    }

    private bool IsAnyManaFlaskActive(int slot)
    {
        if (_activeBuffs.Contains("flask_effect_mana") || 
            _activeBuffs.Contains("flask_effect_mana_not_removed_when_full") || 
            _activeBuffs.Contains("flask_instant_mana_recovery_at_end_of_effect")) return true;
        var inventory = GetFlaskInventory();
        var flaskItem = inventory?[slot, 0];
        if (flaskItem?.Item != null && flaskItem.Item.TryGetComponent<Flask>(out var flask))
        {
            return GetFlaskBuffNames(flask).Any(b => _activeBuffs.Contains(b));
        }
        return false;
    }

    private IEnumerable<string> GetFlaskBuffNames(Flask flask)
    {
        var type = flask.M.Read<int>(flask.Address + 0x28, 0x20);
        if (type == 1) return LifeBuffs;
        if (type == 2) return ManaBuffs;
        if (type == 3) return HybridBuffs;
        if (type == 4)
        {
            var name = flask.M.ReadStringU(flask.M.Read<long>(flask.Address + 0x28, 0x18, 0x0));
            if (!string.IsNullOrEmpty(name)) return new[] { name };
        }
        return Enumerable.Empty<string>();
    }

    private double GetVitalPercentage(VitalStruct vital)
    {
        if (Settings.TreatReservationAsMax.Value)
        {
            if (vital.Unreserved <= 0) return 100;
            return (double)vital.Current / vital.Unreserved * 100;
        }
        if (vital.Max <= 0) return 100;
        return (double)vital.Current / vital.Max * 100;
    }

    private void UpdateJitter()
    {
        _currentLifeJitter = _random.Next(0, Settings.RandomDelayJitter.Value + 1);
        _currentManaJitter = _random.Next(0, Settings.RandomDelayJitter.Value + 1);
    }

    private void TriggerFlash(int slotIndex)
    {
        if (!Settings.FlashOnUse.Value) return;
        _flashTriggers[slotIndex] = DateTime.Now;
    }

    public override void Render()
    {
        if (!Settings.Enable.Value || !GameController.IngameState.InGame) return;

        if (Settings.FlashOnUse.Value && _flashTriggers.Count > 0) DrawFlashes();
        if (Settings.ShowCharges.Value) DrawAllFlaskCharges();

        if (Settings.ShowDebug.Value)
        {
            var player = GameController.Player;
            var life = player?.GetComponent<Life>();
            if (life != null)
            {
                var hp = GetVitalPercentage(life.Health);
                var mp = GetVitalPercentage(life.Mana);
                var inv = GetFlaskInventory();
                
                string GetSlotStatus(int slot) {
                    var item = inv?[slot, 0];
                    if (item?.Item == null) return "Empty";
                    var charges = item.Item.GetComponent<Charges>();
                    if (charges == null) return "No Charges";
                    
                    bool cd = (slot == 0 ? _lifeStopwatch : _manaStopwatch).ElapsedMilliseconds >= (slot == 0 ? Settings.LifeFlaskDelay.Value + _currentLifeJitter : Settings.ManaFlaskDelay.Value + _currentManaJitter);
                    bool buff = (slot == 0 ? IsAnyLifeFlaskActive(slot) : IsAnyManaFlaskActive(slot));
                    bool keySet = (slot == 0 ? Settings.LifeHotkey.Value.Key : Settings.ManaHotkey.Value.Key) != Keys.None;
                    bool chargesReady = charges.NumCharges >= charges.ChargesPerUse;
                    
                    return string.Format("C:{0}/R:{1} | CD:{2} | Buff:{3} | Key:{4} | OK:{5}", charges.NumCharges, charges.ChargesPerUse, cd, buff, keySet, (chargesReady && cd && !buff && keySet));
                }

                var sb = new StringBuilder();
                sb.AppendLine("BLOCKER: " + _currentBlocker);
                sb.AppendLine(string.Format("HP: {0:F1}% | MP: {1:F1}% | Logout: {2}", hp, mp, _lastLogoutReason));
                sb.AppendLine("Slot 0: " + GetSlotStatus(0));
                sb.AppendLine("Slot 1: " + GetSlotStatus(1));
                sb.AppendLine("Buffs: " + string.Join(", ", _activeBuffs.Where(b => b.Contains("flask"))));
                sb.AppendLine("Input Log:");
                foreach(var log in _debugLog) sb.AppendLine("  " + log);

                Graphics.DrawTextWithBackground(sb.ToString(), new Vector2(500, 200), Color.Yellow, Color.Black);
            }
        }
    }

    private void DrawFlashes()
    {
        var now = DateTime.Now;
        var duration = Settings.FlashDuration.Value;
        _removalBuffer.Clear();

        foreach (var trigger in _flashTriggers)
        {
            var elapsed = (now - trigger.Value).TotalMilliseconds;
            if (elapsed >= duration)
            {
                _removalBuffer.Add(trigger.Key);
                continue;
            }

            var opacity = 1.0f - (float)(elapsed / duration);
            var color = Settings.FlashColor.Value;
            var finalColor = Color.FromArgb((int)(color.A * opacity), color.R, color.G, color.B);
            DrawRectangleOnFlask(trigger.Key, finalColor);
        }

        foreach (var key in _removalBuffer)
        {
            _flashTriggers.Remove(key);
        }
    }

    private void DrawAllFlaskCharges()
    {
        var inv = GetFlaskInventory();
        if (inv == null) return;
        for (int i = 0; i < 2; i++)
        {
            var item = inv[i, 0];
            if (item?.Item == null) continue;
            var charges = item.Item.GetComponent<Charges>();
            if (charges != null) DrawTextOnFlask(i, charges.NumCharges, charges.ChargesMax);
        }
    }

    private ServerInventory GetFlaskInventory()
    {
        if (_cachedFlaskInventory != null && _cachedFlaskInventory.Address != 0) return _cachedFlaskInventory;
        _cachedFlaskInventory = GameController.IngameState.ServerData.PlayerInventories
            .LastOrDefault(x => x.TypeId == InventoryNameE.Flask1)?.Inventory;
        return _cachedFlaskInventory;
    }

    private void DrawRectangleOnFlask(int slot, Color color)
    {
        var panel = GameController.IngameState.IngameUi?.GameUI?.FlaskPanel;
        if (panel == null || !panel.IsVisible || slot >= panel.ChildCount) return;
        var element = panel.Children[slot];
        if (element != null && element.IsVisible) Graphics.DrawBox(element.GetClientRect(), color);
    }

    private void DrawTextOnFlask(int slot, int current, int max)
    {
        var panel = GameController.IngameState.IngameUi?.GameUI?.FlaskPanel;
        if (panel == null || !panel.IsVisible || slot >= panel.ChildCount) return;
        var element = panel.Children[slot];
        if (element == null || !element.IsVisible) return;

        var rect = element.GetClientRect();
        var text = current + "/" + max;
        var textSize = Graphics.MeasureText(text);
        var pos = new Vector2(rect.Center.X - textSize.X / 2, rect.Top - textSize.Y);
        
        Graphics.DrawBox(new ExileCore2.Shared.RectangleF(pos.X - 2, pos.Y - 2, textSize.X + 4, textSize.Y + 4), Color.FromArgb(150, 0, 0, 0));
        if (current < max * 0.1f)
        {
            var curStr = current.ToString();
            var curSize = Graphics.DrawText(curStr, pos, Color.Red);
            Graphics.DrawText("/" + max, new Vector2(pos.X + curSize.X, pos.Y), Color.White);
        }
        else Graphics.DrawText(text, pos, Color.White);
    }

    public override void DrawSettings()
    {
        ImGui.SeparatorText("Main Configuration");
        var enable = Settings.Enable.Value;
        if (ImGui.Checkbox("Enable AutoFlask", ref enable)) Settings.Enable.Value = enable;
        HelpMarker("Global master switch for the plugin.");
        
        ImGui.SeparatorText("Flask Modules");
        
        ImGui.PushStyleColor(ImGuiCol.Text, Color.Red.ToImguiVec4());
        bool lifeOpen = ImGui.TreeNodeEx("Life Flask Settings##Life", ImGuiTreeNodeFlags.SpanAvailWidth);
        ImGui.PopStyleColor();
        if (lifeOpen)
        {
            var enLife = Settings.EnableLife.Value;
            if (ImGui.Checkbox("Enable Auto-Life", ref enLife)) Settings.EnableLife.Value = enLife;
            HelpMarker("Enable or disable automatic life flask usage.");

            var lifeThr = Settings.LifeThreshold.Value;
            if (ImGui.SliderInt("Life Threshold %", ref lifeThr, 0, 100)) Settings.LifeThreshold.Value = lifeThr;
            HelpMarker("Trigger the life flask when health drops below this percentage.");

            var panicLife = Settings.PanicLifeThreshold.Value;
            if (ImGui.SliderInt("Panic Threshold %", ref panicLife, 0, 100)) Settings.PanicLifeThreshold.Value = panicLife;
            HelpMarker("Emergency trigger that ignores active buffs and cooldowns.");

            var lifeDelay = Settings.LifeFlaskDelay.Value;
            if (ImGui.SliderInt("Cooldown (ms)", ref lifeDelay, 0, 5000)) Settings.LifeFlaskDelay.Value = lifeDelay;
            HelpMarker("Minimum time to wait between flask uses.");

            var minLife = Settings.MinLifeCharges.Value;
            if (ImGui.SliderInt("Min Charges to Keep", ref minLife, 0, 50)) Settings.MinLifeCharges.Value = minLife;
            HelpMarker("Won't use the flask if it would leave fewer than this many charges.");
            
            ImGui.PushID("LifeKeyPicker");
            Settings.LifeHotkey.DrawPickerButton("Flask Key: " + Settings.LifeHotkey.Value.Key);
            HelpMarker("The hotkey used to trigger this flask.");
            ImGui.PopID();
            ImGui.TreePop();
        }

        ImGui.PushStyleColor(ImGuiCol.Text, Color.DeepSkyBlue.ToImguiVec4());
        bool manaOpen = ImGui.TreeNodeEx("Mana Flask Settings##Mana", ImGuiTreeNodeFlags.SpanAvailWidth);
        ImGui.PopStyleColor();
        if (manaOpen)
        {
            var enMana = Settings.EnableMana.Value;
            if (ImGui.Checkbox("Enable Auto-Mana", ref enMana)) Settings.EnableMana.Value = enMana;
            HelpMarker("Enable or disable automatic mana flask usage.");

            var manaThr = Settings.ManaThreshold.Value;
            if (ImGui.SliderInt("Mana Threshold %", ref manaThr, 0, 100)) Settings.ManaThreshold.Value = manaThr;
            HelpMarker("Trigger the mana flask when mana drops below this percentage.");

            var panicMana = Settings.PanicManaThreshold.Value;
            if (ImGui.SliderInt("Panic Threshold %", ref panicMana, 0, 100)) Settings.PanicManaThreshold.Value = panicMana;
            HelpMarker("Emergency trigger that ignores active buffs and cooldowns.");

            var manaDelay = Settings.ManaFlaskDelay.Value;
            if (ImGui.SliderInt("Cooldown (ms)", ref manaDelay, 0, 5000)) Settings.ManaFlaskDelay.Value = manaDelay;
            HelpMarker("Minimum time to wait between flask uses.");

            var minMana = Settings.MinManaCharges.Value;
            if (ImGui.SliderInt("Min Charges to Keep", ref minMana, 0, 50)) Settings.MinManaCharges.Value = minMana;
            HelpMarker("Won't use the flask if it would leave fewer than this many charges.");

            ImGui.PushID("ManaKeyPicker");
            Settings.ManaHotkey.DrawPickerButton("Flask Key: " + Settings.ManaHotkey.Value.Key);
            HelpMarker("The hotkey used to trigger this flask.");
            ImGui.PopID();
            ImGui.TreePop();
        }

        ImGui.SeparatorText("Auto-Disconnect");
        if (ImGui.TreeNode("Disconnect Settings##Disconnect"))
        {
            var enLog = Settings.EnableLogout.Value;
            if (ImGui.Checkbox("Enable Disconnect Logic", ref enLog)) Settings.EnableLogout.Value = enLog;
            HelpMarker("Main toggle for the auto-disconnect feature.");

            var logThr = Settings.LogoutThreshold.Value;
            if (ImGui.SliderInt("Health % Threshold", ref logThr, 0, 100)) Settings.LogoutThreshold.Value = logThr;
            HelpMarker("Disconnects when health reaches this percentage.");

            ImGui.Spacing();
            if (ImGui.TreeNode("Manual Disconnect Test"))
            {
                if (ImGui.Button("CONFIRM: SEVER TCP CONNECTION")) PerformEmergencyLogout();
                HelpMarker("WARNING: This will instantly kick you to the login screen.");
                ImGui.TreePop();
            }
            ImGui.TreePop();
        }

        ImGui.SeparatorText("Logic & Humanization");
        var debug = Settings.ShowDebug.Value;
        if (ImGui.Checkbox("Show Debug Info", ref debug)) Settings.ShowDebug.Value = debug;
        HelpMarker("Displays real-time vital percentages, active flask buffs, and blocking status on screen.");

        var jitter = Settings.RandomDelayJitter.Value;
        if (ImGui.SliderInt("Random Jitter (ms)", ref jitter, 0, 1000)) Settings.RandomDelayJitter.Value = jitter;
        HelpMarker("Adds a random variation to the cooldown to mimic human behavior.");

        var resMax = Settings.TreatReservationAsMax.Value;
        if (ImGui.Checkbox("Reservation-Aware %", ref resMax)) Settings.TreatReservationAsMax.Value = resMax;
        HelpMarker("Calculate percentages based on unreserved vitals instead of raw maximum.");

        var skipInvul = Settings.SkipInvulnerabilityCheck.Value;
        if (ImGui.Checkbox("Skip Invulnerability Check", ref skipInvul)) Settings.SkipInvulnerabilityCheck.Value = skipInvul;
        HelpMarker("Use flasks even if game says you are invulnerable (fixes false positives).");

        var disTown = Settings.DisableInTown.Value;
        if (ImGui.Checkbox("Disable in Town", ref disTown)) Settings.DisableInTown.Value = disTown;
        HelpMarker("Prevents flask usage while in town zones.");

        var disHide = Settings.DisableInHideout.Value;
        if (ImGui.Checkbox("Disable in Hideout", ref disHide)) Settings.DisableInHideout.Value = disHide;
        HelpMarker("Prevents flask usage while in hideouts.");

        ImGui.SeparatorText("Visuals");
        var flash = Settings.FlashOnUse.Value;
        if (ImGui.Checkbox("Flash Icon on Use", ref flash)) Settings.FlashOnUse.Value = flash;
        HelpMarker("Draws a colored overlay on the flask UI when used.");

        var fDur = Settings.FlashDuration.Value;
        if (ImGui.SliderInt("Flash Duration (ms)", ref fDur, 10, 2000)) Settings.FlashDuration.Value = fDur;
        HelpMarker("The time it takes for the flash effect to completely fade out.");

        Settings.FlashColor.DrawPicker("Flash Color");
        HelpMarker("The color of the flash overlay.");

        var showChg = Settings.ShowCharges.Value;
        if (ImGui.Checkbox("Overlay Charges", ref showChg)) Settings.ShowCharges.Value = showChg;
        HelpMarker("Draws charge counts (Current/Max) above the flasks on the game screen.");
    }

    private void HelpMarker(string desc)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 35.0f);
            ImGui.TextUnformatted(desc);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    private bool CanUseFlask(int slotIndex, int minChargesToKeep)
    {
        var inventory = GetFlaskInventory();
        var flaskItem = inventory?[slotIndex, 0];
        if (flaskItem?.Item == null) return false;
        var charges = flaskItem.Item.GetComponent<Charges>();
        if (charges == null) return false;
        return charges.NumCharges >= charges.ChargesPerUse && (charges.NumCharges - charges.ChargesPerUse) >= minChargesToKeep;
    }
}