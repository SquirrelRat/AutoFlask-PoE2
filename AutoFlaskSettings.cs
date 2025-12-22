using ExileCore2.Shared.Interfaces;
using ExileCore2.Shared.Nodes;
using ExileCore2.Shared.Attributes;
using System.Windows.Forms;
using Color = System.Drawing.Color;

namespace AutoFlask;

public class AutoFlaskSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new ToggleNode(false);

    [Menu("Life Flask Settings", 100)]
    public ToggleNode EnableLife { get; set; } = new ToggleNode(true);

    [Menu("Life Threshold", "Trigger life flask when health is below this %", 101, 100)]
    public RangeNode<int> LifeThreshold { get; set; } = new RangeNode<int>(50, 0, 100);

    [Menu("Panic Life Threshold", "Emergency trigger (ignores buff/delay)", 102, 100)]
    public RangeNode<int> PanicLifeThreshold { get; set; } = new RangeNode<int>(25, 0, 100);

    [Menu("Life Flask Delay (ms)", "Minimum time between uses", 103, 100)]
    public RangeNode<int> LifeFlaskDelay { get; set; } = new RangeNode<int>(1000, 0, 5000);

    [Menu("Min Life Charges", "Don't use if charges are below this", 104, 100)]
    public RangeNode<int> MinLifeCharges { get; set; } = new RangeNode<int>(0, 0, 50);

    [Menu("Life Flask Key", parentIndex = 100)]
    public HotkeyNodeV2 LifeHotkey { get; set; } = new HotkeyNodeV2(Keys.D1);


    [Menu("Mana Flask Settings", 200)]
    public ToggleNode EnableMana { get; set; } = new ToggleNode(true);

    [Menu("Mana Threshold", "Trigger mana flask when mana is below this %", 201, 200)]
    public RangeNode<int> ManaThreshold { get; set; } = new RangeNode<int>(50, 0, 100);

    [Menu("Panic Mana Threshold", "Emergency trigger (ignores buff/delay)", 202, 200)]
    public RangeNode<int> PanicManaThreshold { get; set; } = new RangeNode<int>(25, 0, 100);

    [Menu("Mana Flask Delay (ms)", "Minimum time between uses", 203, 200)]
    public RangeNode<int> ManaFlaskDelay { get; set; } = new RangeNode<int>(1000, 0, 5000);

    [Menu("Min Mana Charges", "Don't use if charges are below this", 204, 200)]
    public RangeNode<int> MinManaCharges { get; set; } = new RangeNode<int>(0, 0, 50);

    [Menu("Mana Flask Key", parentIndex = 200)]
    public HotkeyNodeV2 ManaHotkey { get; set; } = new HotkeyNodeV2(Keys.D2);


    [Menu("Auto-Disconnect Settings", 500)]
    public ToggleNode EnableLogout { get; set; } = new ToggleNode(false);

    [Menu("Logout Threshold", "Instantly disconnect when health is below this %", 501, 500)]
    public RangeNode<int> LogoutThreshold { get; set; } = new RangeNode<int>(10, 0, 100);

    [Menu("Test Auto-Disconnect", "Sever TCP connection immediately to test functionality", 502, 500)]
    public ButtonNode LogoutTest { get; set; } = new ButtonNode();


    [Menu("Global & Humanization", 300)]
    public EmptyNode HumanizationStub { get; set; }

    [Menu("Show Debug Info", "Displays current HP/MP and flask status on screen", 301, 300)]
    public ToggleNode ShowDebug { get; set; } = new ToggleNode(false);

    [Menu("Random Delay Jitter (ms)", "Adds a random amount up to this to the delay", 302, 300)]
    public RangeNode<int> RandomDelayJitter { get; set; } = new RangeNode<int>(200, 0, 1000);

    [Menu("Use Unreserved as Max", "Calculate % based on unreserved health/mana", 303, 300)]
    public ToggleNode TreatReservationAsMax { get; set; } = new ToggleNode(true);

    [Menu("Skip Invulnerability Check", "Use flasks even if game says you are invulnerable", 304, 300)]
    public ToggleNode SkipInvulnerabilityCheck { get; set; } = new ToggleNode(true);

    [Menu("Disable In Town", parentIndex = 300)]
    public ToggleNode DisableInTown { get; set; } = new ToggleNode(true);

    [Menu("Disable In Hideout", parentIndex = 300)]
    public ToggleNode DisableInHideout { get; set; } = new ToggleNode(true);


    [Menu("Visuals", 400)]
    public EmptyNode VisualsStub { get; set; }

    [Menu("Flash On Use", "Flash the flask icon when it is used", 401, 400)]
    public ToggleNode FlashOnUse { get; set; } = new ToggleNode(true);

    [Menu("Flash Duration (ms)", parentIndex = 400)]
    public RangeNode<int> FlashDuration { get; set; } = new RangeNode<int>(500, 10, 2000);

    [Menu("Flash Color", parentIndex = 400)]
    public ColorNode FlashColor { get; set; } = new ColorNode(Color.FromArgb(100, 255, 255, 255));

    [Menu("Show Charges", "Show charges numbers above flasks", 402, 400)]
    public ToggleNode ShowCharges { get; set; } = new ToggleNode(true);
}