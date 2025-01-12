# wiimote-motion-display

A C#/.NET interactive display driven by a real Wii Remote over Bluetooth: motion, pointing, and
gestures mapped to an on-screen canvas in real time. Early scaffold.

A gaming motion controller is a cheap, precise, and genuinely fun way to drive an interactive
display, but the value is in the plumbing: reading the controller over Bluetooth HID, turning noisy
accelerometer and infrared data into stable pointing, motion, and gestures, and mapping that onto
something on screen without lag.

```
dotnet build
dotnet run --project src/MotionDisplay
```

C# / .NET 8, MonoGame for the canvas, Bluetooth HID for the controller. No vendor SDK.
