// src/MotionDisplay/Program.cs
using Microsoft.Xna.Framework;
using MotionInput;
using MotionInput.Hid;
using MotionInput.Wiimote;

namespace MotionDisplay;

/// <summary>
/// Entry point. Picks an input source and hands it to the canvas as an <see cref="IMotionSource"/>.
/// </summary>
/// <remarks>
/// This is the only file in the display project that names a concrete source type, and it names
/// them purely to construct one. Everything downstream sees the interface, which is why the mouse
/// fallback works: no code past this point knows whether it is talking to a Wii Remote.
/// </remarks>
public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool forceMouse = args.Contains("--mouse", StringComparer.OrdinalIgnoreCase);

        IMotionSource? source = forceMouse ? null : TryConnectWiimote();
        Action<double>? poll = null;

        MotionGame game;
        if (source is not null)
        {
            Console.WriteLine($"Using {source.Name}.");
            game = new MotionGame(source);
        }
        else
        {
            if (!forceMouse)
            {
                Console.WriteLine("No Wii Remote found. Falling back to mouse and keyboard.");
                Console.WriteLine("Pair the remote (hold 1+2) and rerun to use real hardware.");
            }

            // The fallback keeps the canvas runnable with no hardware at all, which is what makes
            // the abstraction demonstrable rather than theoretical.
            MotionGame? pending = null;
            var mouse = new MouseMotionSource(() => pending is null
                ? new Point(1280, 720)
                : new Point(
                    pending.GraphicsDevice.Viewport.Width,
                    pending.GraphicsDevice.Viewport.Height));

            mouse.ConnectAsync().GetAwaiter().GetResult();
            source = mouse;
            poll = mouse.Poll;

            // Mouse and keyboard can only be read on the thread owning the window, so this source
            // is pumped from Update instead of a reader thread.
            game = new MotionGame(mouse) { PollSource = poll };
            pending = game;
        }

        try
        {
            game.Run();
        }
        finally
        {
            game.Dispose();
            source.Dispose();
        }
    }

    // Returns null rather than throwing when there is no remote: absent hardware is the normal
    // case for anyone cloning this, not an error.
    private static IMotionSource? TryConnectWiimote()
    {
        HidSharpDevice? hid = null;
        try
        {
            hid = HidSharpDevice.ForWiimote();
            var device = new WiimoteDevice(hid);
            device.ConnectAsync().GetAwaiter().GetResult();
            return device;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            hid?.Dispose();
            return null;
        }
    }
}
