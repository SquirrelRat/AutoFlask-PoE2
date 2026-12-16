using System;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Reflection;
using ExileCore2.Shared.Nodes;
using Hexa.NET.ImGui;
using UiHelpers = SquirrelUi;

// House-shell settings window (sidebar + content, pill toggles, custom sliders),
// adapted from SquirrelStash / IncursionHelper. Writes go straight back into the
// same settings nodes, so a saved settings.json stays readable and the plugin
// reads the same values as before.
namespace AutoFlask;

public partial class AutoFlask
{
    private int _settingsTab;
    private bool _confirmLogout;

    private static readonly string[] SettingsTabs = ["Flasks", "Disconnect", "Behaviour", "Visuals"];

    private string PluginVersion() =>
        typeof(AutoFlask).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "Plugin.Version")?.Value
        ?? typeof(AutoFlask).Assembly.GetName().Version?.ToString(2) ?? "";

    public override void DrawSettings()
    {
        UiHelpers.PushSettingsStyle();
        // Every row in this panel positions itself, so the window's ItemSpacing.y
        // is pure double spacing on top of the row heights. Horizontal spacing
        // stays as the house style set it (help markers, colour pickers).
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 0));
        try
        {
            if (ImGui.BeginChild("##afSide", new Vector2(140, 0), ImGuiChildFlags.None, ImGuiWindowFlags.None))
            {
                for (var i = 0; i < SettingsTabs.Length; i++)
                {
                    if (UiHelpers.SidebarRow(SettingsTabs[i], null, _settingsTab == i, "af" + i, 0))
                        _settingsTab = i;
                }
            }
            ImGui.EndChild();
            ImGui.SameLine();

            if (ImGui.BeginChild("##afMain", new Vector2(0, 0), ImGuiChildFlags.Borders, ImGuiWindowFlags.None))
            {
                UiHelpers.HouseHeader("AutoFlask", PluginVersion());
                switch (_settingsTab)
                {
                    case 1: DrawDisconnectTab(); break;
                    case 2: DrawBehaviourTab(); break;
                    case 3: DrawVisualsTab(); break;
                    default: DrawFlasksTab(); break;
                }
            }
            ImGui.EndChild();
        }
        finally
        {
            ImGui.PopStyleVar(1);
            UiHelpers.PopSettingsStyle();
        }
    }

    private void DrawFlasksTab()
    {
        UiHelpers.SectionHeader("Plugin");
        ToggleRow("Enable AutoFlask", Settings.Enable, "enable", "Turns the whole plugin on or off.");

        UiHelpers.SectionHeader("Life flask");
        ToggleRow("Use life flask", Settings.EnableLife, "enablelife",
            "Presses the life flask key when health drops to the threshold.");
        IntNodeRow(Settings.LifeThreshold, "Health threshold %", "lifethr",
            "Use the flask at or below this health percentage.");
        IntNodeRow(Settings.PanicLifeThreshold, "Panic threshold %", "paniclife",
            "At or below this, the flask fires right away, ignoring the cooldown and any active flask effect. Presses are still at least 400 ms apart.");
        IntNodeRow(Settings.LifeFlaskDelay, "Cooldown ms", "lifedelay",
            "Normal mode waits this long between uses, plus the random extra delay from the Behaviour tab.");
        IntNodeRow(Settings.MinLifeCharges, "Charges to keep", "minlife",
            "The flask is not used if using it would leave fewer charges than this.");
        HouseRows.Hotkey(Settings.LifeHotkey, "Life flask key", "lifehotkey",
            "The key your life flask is bound to in game. The plugin works out which slot holds the life flask, so the flasks can sit in either slot.");

        UiHelpers.SectionHeader("Mana flask");
        ToggleRow("Use mana flask", Settings.EnableMana, "enablemana",
            "Presses the mana flask key when mana drops to the threshold.");
        IntNodeRow(Settings.ManaThreshold, "Mana threshold %", "manathr",
            "Use the flask at or below this mana percentage.");
        IntNodeRow(Settings.PanicManaThreshold, "Panic threshold %", "panicmana",
            "At or below this, the flask fires right away, ignoring the cooldown and any active flask effect. Presses are still at least 400 ms apart.");
        IntNodeRow(Settings.ManaFlaskDelay, "Cooldown ms", "manadelay",
            "Normal mode waits this long between uses, plus the random extra delay from the Behaviour tab.");
        IntNodeRow(Settings.MinManaCharges, "Charges to keep", "minmana",
            "The flask is not used if using it would leave fewer charges than this.");
        HouseRows.Hotkey(Settings.ManaHotkey, "Mana flask key", "manahotkey",
            "The key your mana flask is bound to in game. The plugin works out which slot holds the mana flask, so the flasks can sit in either slot.");
    }

    private void DrawDisconnectTab()
    {
        UiHelpers.SectionHeader("Auto-disconnect");
        ToggleRow("Disconnect at low health", Settings.EnableLogout, "enablelogout",
            "Severs the connection when health reaches the threshold. Does not fire during the grace period after entering an area.");
        IntNodeRow(Settings.LogoutThreshold, "Health threshold %", "logoutthr",
            "Disconnect at or below this health percentage.");

        if (Settings.EnableLogout.Value && Settings.LogoutThreshold.Value >= Settings.PanicLifeThreshold.Value)
        {
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f),
                "The disconnect threshold is at or above the life panic threshold, so the panic flask never gets a chance to fire first.");
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f),
                "Lower the disconnect threshold if you want the flask to try first.");
        }

        UiHelpers.SectionHeader("Test");
        if (!_confirmLogout)
        {
            if (HouseRows.ActionButton("Sever connection now", "logouttest", 1,
                    "Test the disconnect. This kicks you straight to the login screen."))
                _confirmLogout = true;
        }
        else
        {
            var answer = UiHelpers.ConfirmRow("This kicks you to the login screen.", "logout");
            if (answer == 1)
            {
                _confirmLogout = false;
                _lastLogoutReason = "Manual Test Button";
                PerformEmergencyLogout(force: true);
            }
            else if (answer == 2)
            {
                _confirmLogout = false;
            }
        }
    }

    private void DrawBehaviourTab()
    {
        UiHelpers.SectionHeader("Where");
        ToggleRow("Pause in town", Settings.DisableInTown, "disabletown",
            "No automatic flasks or overlays while in town.");
        ToggleRow("Pause in hideout", Settings.DisableInHideout, "disablehideout",
            "No automatic flasks or overlays while in your hideout.");

        UiHelpers.SectionHeader("Checks");
        ToggleRow("Skip invulnerable check", Settings.SkipInvulnerabilityCheck, "skipinvuln",
            "Use flasks even when the game reports the player as invulnerable. Turn this on if flasks stop firing for no clear reason.");
        ToggleRow("Reserved counts as spent", Settings.TreatReservationAsMax, "reservemax",
            "Percentages are worked out from unreserved health and mana, so auras that reserve life or mana do not skew the numbers.");

        UiHelpers.SectionHeader("Timing");
        IntNodeRow(Settings.RandomDelayJitter, "Random extra delay ms", "jitter",
            "Adds up to this much random wait to the cooldown after each use.");

        UiHelpers.SectionHeader("Debug");
        ToggleRow("Show debug overlay", Settings.ShowDebug, "showdebug",
            "Draws health, mana, recent flask presses and the current blocker on screen.");
    }

    private void DrawVisualsTab()
    {
        UiHelpers.SectionHeader("Flask overlay");
        ToggleRow("Flash flask on use", Settings.FlashOnUse, "flashonuse",
            "Draws a fading box over the flask icon when the plugin uses it.");
        IntNodeRow(Settings.FlashDuration, "Flash fade ms", "flashdur",
            "How long the flash takes to fade out.");
        ColourRow(Settings.FlashColor, "Flash colour", "flashcolor");
        ToggleRow("Show charge numbers", Settings.ShowCharges, "showcharges",
            "Draws current and max charges above each flask. The numbers refresh a few times a second.");
    }

    private static void ToggleRow(string label, ToggleNode node, string id, string help = null)
    {
        var value = HouseRows.Toggle(label, node.Value, id, help);
        if (value != node.Value) node.Value = value;
    }

    private static void IntNodeRow(RangeNode<int> node, string label, string id, string help = null)
    {
        HouseRows.NodeSlider(node, label, id, help);
    }

    private static void ColourRow(ColorNode node, string label, string id)
    {
        var c = node.Value;
        var v = new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
        var start = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(start + new Vector2(44, 3));
        ImGui.Text(label);
        ImGui.SetCursorScreenPos(start + new Vector2(270, 0));
        ImGui.SetNextItemWidth(220);
        if (ImGui.ColorEdit4("##" + id, ref v, ImGuiColorEditFlags.AlphaBar))
            node.Value = Color.FromArgb((int)(v.W * 255), (int)(v.X * 255), (int)(v.Y * 255), (int)(v.Z * 255));
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + ImGui.GetTextLineHeight() + 8));
    }
}
