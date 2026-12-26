using Avalonia.Input;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Hardwares;
using TypeOEngine.Typedeaf.Desktop;
using TypeOEngine.Typedeaf.Desktop.Engine.Hardwares;
using TypeOEngine.Typedeaf.Desktop.Engine.Hardwares.Interfaces;

namespace TypeDTK.View.Viewer;

internal sealed class ViewerDesktopModule : DesktopModule
{
    protected override void LoadExtensions(TypeO typeO)
    {
        base.LoadExtensions(typeO);
        typeO.Context.Hardwares[typeof(IKeyboardHardware)] = new ViewerKeyboardHardware();
    }
}

internal sealed class ViewerKeyboardHardware : Hardware, IKeyboardHardware
{
    private HashSet<KeyboardKey> Current = new();
    private HashSet<KeyboardKey> Previous = new();

    public void SetState(IEnumerable<KeyboardKey> keys)
    {
        (Current, Previous) = (Previous, Current);
        Current.Clear();
        Current.UnionWith(keys);
    }

    public bool CurrentKeyDownEvent(KeyboardKey key) => Current.Contains(key);
    public bool CurrentKeyUpEvent(KeyboardKey key) => !Current.Contains(key);
    public bool OldKeyDownEvent(KeyboardKey key) => Previous.Contains(key);
    public bool OldKeyUpEvent(KeyboardKey key) => !Previous.Contains(key);

    protected override void Initialize() { }
    protected override void Cleanup() { }

    public static KeyboardKey Translate(PhysicalKey key) => key switch
    {
        >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => KeyboardKey.D0 + (key - PhysicalKey.Digit0),
        >= PhysicalKey.NumPad0 and <= PhysicalKey.NumPad9 => KeyboardKey.KeyPad0 + (key - PhysicalKey.NumPad0),
        PhysicalKey.Backquote => KeyboardKey.GraveAccent,
        PhysicalKey.BracketLeft => KeyboardKey.LeftBracket,
        PhysicalKey.BracketRight => KeyboardKey.RightBracket,
        PhysicalKey.Quote => KeyboardKey.Apostrophe,
        PhysicalKey.AltLeft => KeyboardKey.LeftAlt,
        PhysicalKey.AltRight => KeyboardKey.RightAlt,
        PhysicalKey.ControlLeft => KeyboardKey.LeftControl,
        PhysicalKey.ControlRight => KeyboardKey.RightControl,
        PhysicalKey.MetaLeft => KeyboardKey.LeftSuper,
        PhysicalKey.MetaRight => KeyboardKey.RightSuper,
        PhysicalKey.ShiftLeft => KeyboardKey.LeftShift,
        PhysicalKey.ShiftRight => KeyboardKey.RightShift,
        PhysicalKey.ArrowDown => KeyboardKey.Down,
        PhysicalKey.ArrowLeft => KeyboardKey.Left,
        PhysicalKey.ArrowRight => KeyboardKey.Right,
        PhysicalKey.ArrowUp => KeyboardKey.Up,
        PhysicalKey.ContextMenu => KeyboardKey.Menu,
        PhysicalKey.NumPadAdd => KeyboardKey.KeyPadAdd,
        PhysicalKey.NumPadDecimal => KeyboardKey.KeyPadDecimal,
        PhysicalKey.NumPadDivide => KeyboardKey.KeyPadDivide,
        PhysicalKey.NumPadEnter => KeyboardKey.KeyPadEnter,
        PhysicalKey.NumPadEqual => KeyboardKey.KeyPadEqual,
        PhysicalKey.NumPadMultiply => KeyboardKey.KeyPadMultiply,
        PhysicalKey.NumPadSubtract => KeyboardKey.KeyPadSubtract,
        _ => SharedKeys.GetValueOrDefault(key, KeyboardKey.Unknown)
    };

    private static readonly Dictionary<PhysicalKey, KeyboardKey> SharedKeys = Enum.GetValues<PhysicalKey>()
        .Distinct()
        .Select(key => (Key: key, Matches: Enum.TryParse<KeyboardKey>(key.ToString(), out var mapped), Mapped: mapped))
        .Where(entry => entry.Matches)
        .ToDictionary(entry => entry.Key, entry => entry.Mapped);
}
