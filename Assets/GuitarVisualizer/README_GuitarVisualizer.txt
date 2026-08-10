Guitar Input + Reactive Visualizer — Setup
==========================================

1) Windows audio
   - Open Windows Sound settings → Recording.
   - Make sure your Apollo input or Apollo Virtual channel is enabled and
     visible as a recording device (not disabled / exclusive-only).
   - You can keep monitoring the guitar through UAD Console as usual.

2) Unity
   - Open this project in Unity 6 and load Assets/Scenes/SampleScene.
   - Press Play.
   - Check the Console for lines like:
       [GuitarInput] Found N microphone device(s):
       [GuitarInput]   [0] ...
   - Those names are the exact strings Unity sees.

3) Device selection (optional)
   - Select the GuitarVisualizer object in the Hierarchy (created at Play if
     missing, or add GuitarInputController yourself).
   - On GuitarInputController, set Preferred Device Name to the Apollo /
     Virtual device name from the Console log.
   - Leave it blank to use the default (first) device.

4) Monitoring
   - Keep Mute Monitoring enabled (default ON).
   - Unity should only read the input for visuals; leave speaker monitoring
     in UAD Console so you do not get a second delayed mic path from Unity.

5) Later extensions (see code comments)
   - Pitch detection
   - Distortion / amp sims
   - Delay / reverb / modulation
   - Other guitar FX driven by Volume01 / Spectrum
