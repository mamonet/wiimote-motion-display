// src/MotionDisplay/InputMapping.cs
using MotionInput;
using MotionInput.Gestures;

namespace MotionDisplay;

/// <summary>Things the canvas can be told to do. The canvas switches on these, never on buttons.</summary>
public enum CanvasAction
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>Hold to grab whatever is under the pointer, release to throw it.</summary>
    Grab,
    /// <summary>Hold to lay down a freehand stroke.</summary>
    Draw,
    /// <summary>Clear the drawing layer.</summary>
    ClearDrawing,
    /// <summary>Scatter the objects with a random impulse.</summary>
    Scatter,
    /// <summary>Return the objects to their start layout.</summary>
    ResetLayout,
    /// <summary>Cycle the stroke colour.</summary>
    CycleColor,
    /// <summary>Show or hide the HUD.</summary>
    ToggleHud,
    /// <summary>Quit.</summary>
    Exit,
}

/// <summary>One button bound to one action, held or edge-triggered.</summary>
/// <param name="Button">Button that drives it.</param>
/// <param name="Action">Action to raise.</param>
/// <param name="Continuous">True for hold-style actions (grab, draw); false to fire on press.</param>
public readonly record struct ButtonBinding(ButtonState Button, CanvasAction Action, bool Continuous);

/// <summary>One gesture bound to one action. Gestures are always edge-triggered.</summary>
/// <param name="Gesture">Gesture that drives it.</param>
/// <param name="Action">Action to raise.</param>
public readonly record struct GestureBinding(GestureKind Gesture, CanvasAction Action);

/// <summary>
/// Maps <see cref="IMotionSource"/> state onto <see cref="CanvasAction"/> values through a table
/// rather than a switch buried in the game loop, so a remap is data: swap the bindings list and
/// nothing in the canvas changes. It is also the only place that knows a button, which keeps the
/// rest of the display working off intent.
/// </summary>
public sealed class InputMapping
{
    private readonly List<ButtonBinding> _buttons;
    private readonly List<GestureBinding> _gestures;
    private ButtonState _previous;

    /// <summary>Creates a mapping from explicit bindings.</summary>
    /// <param name="buttons">Button bindings, evaluated in order.</param>
    /// <param name="gestures">Gesture bindings.</param>
    public InputMapping(IEnumerable<ButtonBinding> buttons, IEnumerable<GestureBinding> gestures)
    {
        _buttons = [.. buttons];
        _gestures = [.. gestures];
    }

    /// <summary>
    /// The stock layout: B grabs and throws, A draws, the D-pad and 1/2 handle canvas commands.
    /// Works identically on the Wii Remote and on <see cref="MouseMotionSource"/>, because the
    /// mapping is expressed in <see cref="ButtonState"/>, not in hardware.
    /// </summary>
    public static InputMapping Default() => new(
        [
            new ButtonBinding(ButtonState.B, CanvasAction.Grab, true),
            new ButtonBinding(ButtonState.A, CanvasAction.Draw, true),
            new ButtonBinding(ButtonState.Minus, CanvasAction.ClearDrawing, false),
            new ButtonBinding(ButtonState.Plus, CanvasAction.Scatter, false),
            new ButtonBinding(ButtonState.One, CanvasAction.CycleColor, false),
            new ButtonBinding(ButtonState.Two, CanvasAction.ToggleHud, false),
            new ButtonBinding(ButtonState.Up, CanvasAction.ResetLayout, false),
            new ButtonBinding(ButtonState.Home, CanvasAction.Exit, false),
        ],
        [
            new GestureBinding(GestureKind.Shake, CanvasAction.Scatter),
            new GestureBinding(GestureKind.Swing, CanvasAction.ClearDrawing),
            new GestureBinding(GestureKind.Flick, CanvasAction.CycleColor),
        ]);

    /// <summary>Actions whose button is held this frame.</summary>
    public HashSet<CanvasAction> Held { get; } = [];

    /// <summary>Actions triggered by a press or gesture this frame.</summary>
    public List<CanvasAction> Triggered { get; } = [];

    /// <summary>Clears the latches. Call before <see cref="Apply"/> each frame.</summary>
    public void Begin()
    {
        Held.Clear();
        Triggered.Clear();
    }

    /// <summary>Resolves a snapshot into held and triggered actions.</summary>
    /// <param name="state">Sampled source state.</param>
    public void Apply(in MotionState state)
    {
        ButtonState now = state.Buttons;
        ButtonState pressed = now & ~_previous;

        foreach (ButtonBinding b in _buttons)
        {
            if (b.Continuous)
            {
                if ((now & b.Button) != 0)
                {
                    Held.Add(b.Action);
                }
            }
            else if ((pressed & b.Button) != 0)
            {
                Triggered.Add(b.Action);
            }
        }

        _previous = now;
    }

    /// <summary>Resolves a recognised gesture into a triggered action.</summary>
    /// <param name="gesture">Gesture that fired this frame.</param>
    public void ApplyGesture(GestureKind gesture)
    {
        if (gesture == GestureKind.None)
        {
            return;
        }

        foreach (GestureBinding g in _gestures)
        {
            if (g.Gesture == gesture)
            {
                Triggered.Add(g.Action);
            }
        }
    }

    /// <summary>True when the action's button is held.</summary>
    /// <param name="action">Action to test.</param>
    public bool IsHeld(CanvasAction action) => Held.Contains(action);

    /// <summary>True when the action fired this frame.</summary>
    /// <param name="action">Action to test.</param>
    public bool WasTriggered(CanvasAction action) => Triggered.Contains(action);
}
