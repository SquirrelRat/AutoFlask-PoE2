using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Windows.Forms;
using ExileCore2;
using ExileCore2.PoEMemory;
using ExileCore2.PoEMemory.Components;
using ExileCore2.PoEMemory.MemoryObjects;
using ExileCore2.Shared.Enums;
using ExileCore2.Shared.Helpers;
using ExileCore2.Shared.Nodes;
using GameOffsets2;
using ImGuiNET;
using Color = System.Drawing.Color;

namespace AutoFlask;

public partial class AutoFlask : BaseSettingsPlugin<AutoFlaskSettings>
{
    private readonly Stopwatch _lifeStopwatch = new Stopwatch();
    private readonly Stopwatch _manaStopwatch = new Stopwatch();
    private readonly Stopwatch _tickThrottle = new Stopwatch();
    private readonly Stopwatch _areaEntered = new Stopwatch();
    private readonly Stopwatch _chargeDrawThrottle = new Stopwatch();
    private readonly Stopwatch _debugThrottle = new Stopwatch();
    private readonly Stopwatch _buffThrottle = new Stopwatch();
    private readonly Random _random = new Random();

    // Emergency logout is suppressed for this long after entering an area (spawn
    // protection / reconnect settle), and panic re-presses are floored at this interval.
    private const int LogoutAreaGraceMs = 4000;
    private const int PanicMinIntervalMs = 400;
    private const int LogoutRetryMs = 5000;
    private long _nextLogoutAllowedAtMs;
    
    private int _currentLifeJitter = 0;
    private int _currentManaJitter = 0;

    private readonly Dictionary<int, DateTime> _flashTriggers = new Dictionary<int, DateTime>();
    private readonly List<int> _removalBuffer = new List<int>(2);
    private readonly List<string> _debugLog = new List<string>();
    private string _currentBlocker = "None";
    private string _lastLogoutReason = "None";

    private ServerInventory _cachedFlaskInventory;
    private HashSet<string> _activeBuffs = new HashSet<string>();

    // Flask component type (1=life, 2=mana, 3=hybrid, 4=custom buff) read once per flask
    // address from raw memory, then cached. CustomName only set for type 4.
    private sealed class FlaskInfo
    {
        public int Type;
        public string CustomName;
    }
    private readonly Dictionary<long, FlaskInfo> _flaskInfoCache = new Dictionary<long, FlaskInfo>();

    // Per-slot charge overlay cache: component + rendered text, rebuilt only on change.
    private readonly Charges[] _cachedCharges = new Charges[2];
    private readonly long[] _cachedChargesItemAddress = new long[2];
    private readonly string[] _chargeText = new string[2];
    private readonly int[] _chargeTextNum = { -1, -1 };
    private readonly int[] _chargeTextMax = { -1, -1 };
    private readonly Vector2[] _chargeTextSize = new Vector2[2];
    // Displayed charge values refreshed at 10 Hz, drawn from cache every frame.
    private readonly int[] _displayChargeNum = { -1, -1 };
    private readonly int[] _displayChargeMax = { -1, -1 };
    private string _debugTextCache;
    private Element _flaskPanel;

    private static readonly string[] LifeBuffs = { "flask_effect_life" };
    private static readonly string[] ManaBuffs = { "flask_effect_mana" };
    private static readonly string[] HybridBuffs = { "flask_effect_life", "flask_effect_mana" };

    public override bool Initialise()
    {
        Name = "AutoFlask";
        _lifeStopwatch.Start();
        _manaStopwatch.Start();
        _tickThrottle.Start();
        _areaEntered.Start();
        _chargeDrawThrottle.Start();
        _debugThrottle.Start();
        _buffThrottle.Start();
        UpdateLifeJitter();
        UpdateManaJitter();
        // Logout throttle starts expired: _nextLogoutAllowedAtMs defaults to 0, so an
        // emergency in the first seconds after load is never silently suppressed.

        Settings.LogoutTest.OnPressed = () =>
        {
            _lastLogoutReason = "Manual Test Button";
            PerformEmergencyLogout(force: true);
        };

        return true;
    }

    public override void AreaChange(AreaInstance area)
    {
        _cachedFlaskInventory = null;
        _flaskInfoCache.Clear();
        _flashTriggers.Clear();
        _activeBuffs.Clear();
        _debugTextCache = null;
        Array.Clear(_cachedCharges, 0, _cachedCharges.Length);
        Array.Clear(_cachedChargesItemAddress, 0, _cachedChargesItemAddress.Length);
        Array.Clear(_chargeText, 0, _chargeText.Length);
        Array.Fill(_chargeTextNum, -1);
        Array.Fill(_chargeTextMax, -1);
        Array.Fill(_displayChargeNum, -1);
        Array.Fill(_displayChargeMax, -1);
        _areaEntered.Restart();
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

        // Buffs first: grace_period (spawn protection) must suppress the logout below,
        // otherwise a disconnect/reconnect at low HP re-fires the instant the area refreshes.
        // Rebuilt at ~20 Hz: BuffsList re-parses from memory each access, and flask buffs
        // last seconds, so 50 ms of staleness is irrelevant.
        if (_buffThrottle.ElapsedMilliseconds >= 50)
        {
            _buffThrottle.Restart();
            UpdateBuffCache(player);
        }

        if (_activeBuffs.Contains("grace_period")) { _currentBlocker = "Grace Period"; return; }

        if (Settings.EnableLogout.Value && _areaEntered.ElapsedMilliseconds >= LogoutAreaGraceMs)
        {
            var logoutHp = GetVitalPercentage(life.Health);
            if (logoutHp <= Settings.LogoutThreshold.Value)
            {
                _lastLogoutReason = string.Format("Health {0:F1}% below Threshold {1}%", logoutHp, Settings.LogoutThreshold.Value);
                PerformEmergencyLogout();
                return;
            }
        }

        if (!Settings.SkipInvulnerabilityCheck.Value && life.Invulnerable) { _currentBlocker = "Invulnerable"; return; }
        if (IsChatting()) { _currentBlocker = "Chat Open"; return; }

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

    private bool IsChatting()
    {
        try
        {
            return GameController.IngameState.IngameUi?.ChatTitlePanel?.IsVisible == true;
        }
        catch
        {
            return false;
        }
    }

    private void PerformEmergencyLogout(bool force = false)
    {
        var now = Environment.TickCount64;
        if (!force && now < _nextLogoutAllowedAtMs) return;
        _nextLogoutAllowedAtMs = now + LogoutRetryMs;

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
        if (Settings.LifeHotkey.Value.Key == Keys.None) return;

        var hp = GetVitalPercentage(life.Health);
        bool isPanic = hp <= Settings.PanicLifeThreshold.Value;

        if (!isPanic)
        {
            if (_lifeStopwatch.ElapsedMilliseconds < Settings.LifeFlaskDelay.Value + _currentLifeJitter) return;
            if (hp > Settings.LifeThreshold.Value) return;
        }
        else if (_lifeStopwatch.ElapsedMilliseconds < PanicMinIntervalMs)
        {
            // Panic ignores the configured delay/buff, but still floor the re-press rate:
            // HP stays below panic while healing ticks, and without a floor every 16 ms
            // tick sends another press until the charges are gone.
            return;
        }

        int slot = ResolveSlot(lifeWanted: true);
        if (!isPanic && IsAnyLifeFlaskActive(slot)) return;

        if (CanUseFlask(slot, Settings.MinLifeCharges.Value) &&
            InputHelper.SendInputPress(Settings.LifeHotkey.Value))
        {
            _lifeStopwatch.Restart();
            UpdateLifeJitter();
            TriggerFlash(slot);
            LogUse("Life slot " + slot);
        }
    }

    private void HandleManaFlask(Life life)
    {
        if (Settings.ManaHotkey.Value.Key == Keys.None) return;

        var mp = GetVitalPercentage(life.Mana);
        bool isPanic = mp <= Settings.PanicManaThreshold.Value;

        if (!isPanic)
        {
            if (_manaStopwatch.ElapsedMilliseconds < Settings.ManaFlaskDelay.Value + _currentManaJitter) return;
            if (mp > Settings.ManaThreshold.Value) return;
        }
        else if (_manaStopwatch.ElapsedMilliseconds < PanicMinIntervalMs)
        {
            return;
        }

        int slot = ResolveSlot(lifeWanted: false);
        if (!isPanic && IsAnyManaFlaskActive(slot)) return;

        if (CanUseFlask(slot, Settings.MinManaCharges.Value) &&
            InputHelper.SendInputPress(Settings.ManaHotkey.Value))
        {
            _manaStopwatch.Restart();
            UpdateManaJitter();
            TriggerFlash(slot);
            LogUse("Mana slot " + slot);
        }
    }

    private void LogUse(string what)
    {
        _debugLog.Add(DateTime.Now.ToString("HH:mm:ss") + " " + what);
        while (_debugLog.Count > 20) _debugLog.RemoveAt(0);
    }

    private bool IsAnyLifeFlaskActive(int slot)
    {
        if (_activeBuffs.Contains("flask_effect_life")) return true;
        return IsSlotFlaskBuffActive(slot);
    }

    private bool IsAnyManaFlaskActive(int slot)
    {
        if (_activeBuffs.Contains("flask_effect_mana") ||
            _activeBuffs.Contains("flask_effect_mana_not_removed_when_full") ||
            _activeBuffs.Contains("flask_instant_mana_recovery_at_end_of_effect")) return true;
        return IsSlotFlaskBuffActive(slot);
    }

    private bool IsSlotFlaskBuffActive(int slot)
    {
        var info = GetFlaskInfo(slot);
        if (info == null) return false;
        string[] names;
        switch (info.Type)
        {
            case 1: names = LifeBuffs; break;
            case 2: names = ManaBuffs; break;
            case 3: names = HybridBuffs; break;
            case 4: return !string.IsNullOrEmpty(info.CustomName) && _activeBuffs.Contains(info.CustomName);
            default: return false;
        }
        for (int i = 0; i < names.Length; i++)
            if (_activeBuffs.Contains(names[i])) return true;
        return false;
    }

    // Which physical slot holds the wanted flask kind. Falls back to the conventional
    // 0=life / 1=mana when a flask type is unknown (no flask, unreadable, unrecognised).
    private int ResolveSlot(bool lifeWanted)
    {
        int fallback = lifeWanted ? 0 : 1;
        int wanted = lifeWanted ? 1 : 2;
        int hybridSlot = -1;
        for (int slot = 0; slot < 2; slot++)
        {
            var info = GetFlaskInfo(slot);
            if (info == null) continue;
            if (info.Type == wanted) return slot;
            if (info.Type == 3 && hybridSlot < 0) hybridSlot = slot;
        }
        return hybridSlot >= 0 ? hybridSlot : fallback;
    }

    private FlaskInfo GetFlaskInfo(int slot)
    {
        var inventory = GetFlaskInventory();
        var flaskItem = inventory?[slot, 0];
        if (flaskItem?.Item == null || !flaskItem.Item.TryGetComponent<Flask>(out var flask)) return null;

        if (_flaskInfoCache.TryGetValue(flask.Address, out var cached)) return cached;

        var info = new FlaskInfo { Type = -1 };
        try
        {
            var type = flask.M.Read<int>(flask.Address + 0x28, 0x20);
            info.Type = type;
            if (type == 4)
            {
                var name = flask.M.ReadStringU(flask.M.Read<long>(flask.Address + 0x28, 0x18, 0x0));
                if (!string.IsNullOrEmpty(name)) info.CustomName = name;
            }
        }
        catch
        {
            return null;
        }

        if (_flaskInfoCache.Count > 16) _flaskInfoCache.Clear();
        _flaskInfoCache[flask.Address] = info;
        return info;
    }

    private double GetVitalPercentage(VitalStruct vital)
    {
        if (Settings.TreatReservationAsMax.Value)
        {
            // A fully reserved pool is 0% available, not 100%: reporting 100 would
            // permanently hide e.g. a fully-reserved mana pool from the mana handler.
            if (vital.Unreserved <= 0) return vital.Current <= 0 ? 0 : 100;
            return (double)vital.Current / vital.Unreserved * 100;
        }
        if (vital.Max <= 0) return vital.Current <= 0 ? 0 : 100;
        return (double)vital.Current / vital.Max * 100;
    }

    private void UpdateLifeJitter()
    {
        _currentLifeJitter = _random.Next(0, Settings.RandomDelayJitter.Value + 1);
    }

    private void UpdateManaJitter()
    {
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

        var area = GameController.Area?.CurrentArea;
        if (Settings.DisableInTown.Value && area != null && area.IsTown) return;
        if (Settings.DisableInHideout.Value && area != null && area.IsHideout) return;

        var player = GameController.Player;
        if (player == null || player.IsDead) return;

        // One panel lookup + visibility check per frame, shared by flashes and charges.
        _flaskPanel = GameController.IngameState.IngameUi?.GameUI?.FlaskPanel;
        bool panelVisible = _flaskPanel != null && _flaskPanel.IsVisible;

        if (panelVisible && Settings.FlashOnUse.Value && _flashTriggers.Count > 0) DrawFlashes();
        if (panelVisible && Settings.ShowCharges.Value) DrawAllFlaskCharges();

        if (Settings.ShowDebug.Value)
        {
            var life = player.GetComponent<Life>();
            if (life != null)
            {
                // Rebuild at 10 Hz and reuse: building this string every frame allocates heavily.
                if (_debugThrottle.ElapsedMilliseconds >= 100)
                {
                    _debugThrottle.Restart();
                    _debugTextCache = BuildDebugText(life);
                }
                if (_debugTextCache != null)
                    Graphics.DrawTextWithBackground(_debugTextCache, new Vector2(500, 200), Color.Yellow, Color.Black);
            }
        }
    }

    private string BuildDebugText(Life life)
    {
        var hp = GetVitalPercentage(life.Health);
        var mp = GetVitalPercentage(life.Mana);
        var inv = GetFlaskInventory();
        int lifeSlot = ResolveSlot(lifeWanted: true);
        int manaSlot = ResolveSlot(lifeWanted: false);

        string GetSlotStatus(int slot, bool isLife) {
            var item = inv?[slot, 0];
            if (item?.Item == null) return "Empty";
            var charges = item.Item.GetComponent<Charges>();
            if (charges == null) return "No Charges";

            bool cd = (isLife ? _lifeStopwatch : _manaStopwatch).ElapsedMilliseconds >= (isLife ? Settings.LifeFlaskDelay.Value + _currentLifeJitter : Settings.ManaFlaskDelay.Value + _currentManaJitter);
            bool buff = isLife ? IsAnyLifeFlaskActive(slot) : IsAnyManaFlaskActive(slot);
            bool keySet = (isLife ? Settings.LifeHotkey.Value.Key : Settings.ManaHotkey.Value.Key) != Keys.None;
            bool chargesReady = charges.NumCharges >= charges.ChargesPerUse;

            return string.Format("C:{0}/R:{1} | CD:{2} | Buff:{3} | Key:{4} | OK:{5}", charges.NumCharges, charges.ChargesPerUse, cd, buff, keySet, (chargesReady && cd && !buff && keySet));
        }

        var sb = new StringBuilder();
        sb.AppendLine("BLOCKER: " + _currentBlocker);
        sb.AppendLine(string.Format("HP: {0:F1}% | MP: {1:F1}% | Logout: {2}", hp, mp, _lastLogoutReason));
        sb.AppendLine("Life (slot " + lifeSlot + "): " + GetSlotStatus(lifeSlot, true));
        sb.AppendLine("Mana (slot " + manaSlot + "): " + GetSlotStatus(manaSlot, false));
        sb.AppendLine("Buffs: " + string.Join(", ", _activeBuffs.Where(b => b.Contains("flask"))));
        sb.AppendLine("Input Log:");
        foreach(var log in _debugLog) sb.AppendLine("  " + log);
        return sb.ToString();
    }

    private void DrawFlashes()
    {
        var now = DateTime.Now;
        var duration = Math.Max(1, Settings.FlashDuration.Value);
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
        // Refresh the cached numbers at 4 Hz (the inventory fetch behind them is the
        // expensive part), but draw from cache every frame: throttling the draw itself
        // makes the overlay blink.
        if (_chargeDrawThrottle.ElapsedMilliseconds >= 250)
        {
            _chargeDrawThrottle.Restart();
            RefreshChargeCache();
        }

        for (int i = 0; i < 2; i++)
        {
            if (_displayChargeNum[i] >= 0)
                DrawTextOnFlask(i, _displayChargeNum[i], _displayChargeMax[i]);
        }
    }

    private void RefreshChargeCache()
    {
        var inv = GetFlaskInventory();
        for (int i = 0; i < 2; i++)
        {
            var item = inv?[i, 0];
            if (item?.Item == null)
            {
                _cachedCharges[i] = null;
                _cachedChargesItemAddress[i] = 0;
                _displayChargeNum[i] = -1;
                _displayChargeMax[i] = -1;
                continue;
            }
            // Cache the component per flask item; only re-look it up when the item changes.
            var charges = _cachedCharges[i];
            if (charges == null || _cachedChargesItemAddress[i] != item.Item.Address)
            {
                charges = item.Item.GetComponent<Charges>();
                _cachedCharges[i] = charges;
                _cachedChargesItemAddress[i] = item.Item.Address;
            }
            _displayChargeNum[i] = charges != null ? charges.NumCharges : -1;
            _displayChargeMax[i] = charges != null ? charges.ChargesMax : -1;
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
        if (_flaskPanel == null || slot >= _flaskPanel.ChildCount) return;
        var element = _flaskPanel.Children[slot];
        if (element != null) Graphics.DrawBox(element.GetClientRectCache, color);
    }

    private void DrawTextOnFlask(int slot, int current, int max)
    {
        if (_flaskPanel == null || slot >= _flaskPanel.ChildCount) return;
        var element = _flaskPanel.Children[slot];
        if (element == null) return;

        var rect = element.GetClientRectCache;
        // Rebuild the string and re-measure only when the displayed numbers change.
        if (_chargeTextNum[slot] != current || _chargeTextMax[slot] != max)
        {
            _chargeTextNum[slot] = current;
            _chargeTextMax[slot] = max;
            _chargeText[slot] = current + "/" + max;
            _chargeTextSize[slot] = Graphics.MeasureText(_chargeText[slot]);
        }
        var text = _chargeText[slot];
        var textSize = _chargeTextSize[slot];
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

    // Settings UI lives in AutoFlaskSettingsUi.cs (house SquirrelUi shell).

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