# Shaker Router

Routes Star Citizen's audio to your bass shakers through a second sound card (Sound Blaster X4). No VoiceMeeter. Your Windows default device and keyboard volume dial stay untouched.

## Download

Grab **ShakerRouter.exe** from the [latest release](https://github.com/pikkon38/ShakerRouter/releases/latest). It's a single self-contained exe. No installer and no .NET runtime needed.

Put it somewhere you can write to, like `%LOCALAPPDATA%\ShakerRouter\app`, and run it.

**Updates:** the app checks GitHub on startup. When a new release exists, an **Install** button appears at the top. Click it and the app downloads the new exe, swaps it in, and restarts. Settings carry over. You can also hit **Check for updates** at any time.

## Requirements

- Windows 11 (or Windows 10 build 20348+). Process loopback doesn't exist on older builds.
- Your shaker sound card (e.g. Sound Blaster X4) must NOT be the Windows default device. Keep your headset or speakers as the default.

## Releasing a new version

1. Bump `<Version>` in `ShakerRouter.csproj`.
2. Commit and push to `main`. GitHub Actions compiles every push. Check the Actions tab for a green build.
3. Publish a release one of two ways:
   - **Actions > Build > Run workflow**, enter a tag like `v0.3.0`, and run it. Actions creates the release.
   - Or **Releases > Draft a new release**, create the tag, and publish.
4. Actions builds `ShakerRouter.exe` with that version and attaches it to the release. Every running copy offers the update on its next launch.

## Building from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

Double-click **`Update.bat`**. It builds the source in this folder, installs it to `%LOCALAPPDATA%\ShakerRouter\app`, makes Start menu and Desktop shortcuts, and relaunches. If a build fails, the installed version is left alone and the output goes to `build-log.txt`.

Settings and routing profiles live in `%APPDATA%\ShakerRouter\settings.json`. Neither updates nor rebuilds touch them.

## First-time setup

1. **Pick the output.** Choose the Sound Blaster X4 under Shaker Output Device. Leave mode on Shared.
2. **Find your transducers.** Click **Test tone** on each column. It plays through that output's filters and gain. Pick the signal in the bottom bar:
   - **Pulse:** a steady on/off sine. Best for finding which jack is which.
   - **Engine rumble, Gunfire burst, Impact:** game-like effects for judging how each shaker feels.
   - **Sweep 20-120 Hz:** glides low to high with a live readout. Note where a shaker peaks or goes quiet.
3. **Route.** Each matrix cell is a 0 to 100% fader for that game channel into that transducer. Press and drag left or right to change it (hold Shift for fine control). A plain click does nothing. Scroll for 5% steps, Shift+scroll for 1%. Right click turns a cell off and back on at its last level.
   The **Channel level** slider at the end of each row scales that game channel on every output.
   The **Master** slider at the top turns every output up or down together, on top of the channel levels and gains. Use it to quiet everything at night without touching your balance. It applies to every profile and to test tones.
4. **Pick your transducers.** Each output column has a dropdown under its name. Choose the transducer on that jack (Dayton TT25 Puck, BST-1, ButtKicker, and more) and its filters load a baseline. The specs show underneath. If you tweak the filters, it says **Adjusted** and offers **Reset to preset**. Presets never change gain, because safe gain depends on your amp.
5. **Tune.** **Bass only** is the low pass: it cuts everything above the cutoff (60 to 80 Hz is the sweet spot). **Cut subsonic** is the high pass: it cuts rumble below what small shakers can reproduce (20 Hz for pucks). Use gain up to 200% to drive weaker shakers harder.
6. **Play.** Launch Star Citizen. The status line changes to "Capturing StarCitizen.exe". It reattaches on its own when the game restarts.

Everything saves automatically to `%AppData%\ShakerRouter\settings.json`.

## Telemetry mode

Star Citizen can share live game data with apps on your PC. Shaker Router can turn that data into
effects you feel, instead of (or as well as) copying the game's sound.

**Turn it on in the game.** In **Options > Comms, FOIP, VR & Head Tracking**, at the bottom:

- **Local Services Access**: **Local Only** (anything but off)
- **Game Telemetry**: **Yes**

Shaker Router doesn't need Game Telemetry Actions or Debug Info. The **Game Telemetry Passphrase**
is on the same page. (On older builds without these options, add `server.game.telemetry.enabled = 1`
to `user.cfg` in your game folder instead.)

**Turn it on in the app.** In the **What drives your shakers** bar at the top, pick **Telemetry** or **Both**:

- **Game audio:** the audio matrix only, as before.
- **Telemetry:** telemetry effects only. Game audio is not used.
- **Both:** game audio and telemetry effects mixed together.

The app reads the telemetry passphrase from your game profile on its own. If the status says the
passphrase was refused, copy it in the game from **Options > Comms, FOIP, VR & Head Tracking** and paste
it into the Passphrase box. A pasted passphrase is stored encrypted for your Windows user. Clear the box to go
back to the game profile.

**Route the effects.** A second matrix lists each effect, grouped as Flight, Force feedback, Landing,
Combat, Ship and Character. Each row works like a game channel row. A fader into each shaker, a level
slider (up to 200%, because some values are small), and a meter that shows the effect playing. **Test**
plays that effect at full strength through its routes so you can feel where it lands. The effects then
go through each output's filters, gain and the master volume, just like audio.

| Effect | Feels like | Driven by |
|---|---|---|
| Speed, G-force, Afterburner, Atmosphere buffet | rumble | speed, G meter, boost output, air density × speed |
| Boost kick | hit | engaging the afterburner |
| Stall warning | fast pulse | the game's stick shaker |
| Pitch, Roll, Yaw, Strafe (3 axes) | rumble | the game's force feedback per axis |
| Touchdown, Gear locked | hit | landing (harder landings hit harder), gear finishing |
| Gear moving | rumble | gear, VTOL or transformation moving |
| Gun recoil | pulse | the game's recoil value while firing |
| Taking hits, Shield damage, Hull damage | hit | HIT lamp, shield drops, health drops |
| Missile warning, Proximity warning | pulse | warning lamps |
| Countermeasure | hit | a flare or chaff charge firing |
| Engines on, Quantum spool, Quantum travel | rumble | engine power, quantum drive state |
| Quantum jump/exit | hit | quantum travel starting and ending |
| Heartbeat | double pulse | your character's heart rate |
| Seat in/out, Downed or dead | hit | game events |

Telemetry routes are saved per output device and shared by every game layout. New setups start with
combat on the side shakers, the ship on the seat, and big events everywhere. Speed and Heartbeat play
all the time, so they start off. **Reset telemetry routes** goes back to that.

Shaker Router only reads telemetry. It never sends actions to the game, and the data never leaves
your PC. Shaker Router is an independent project and is not made or supported by Cloud Imperium Games.

## How the profiles work

Star Citizen mixes for whatever your Windows default device is:

| Default device | What the game sends | Profile used |
|---|---|---|
| Stereo headset | FL, FR only | Stereo |
| 5.1 system | FL, FR, C, LFE, SL, SR | 5.1 |
| 7.1 device or virtual 7.1 | All 8 channels | 7.1 |

The app keeps a separate routing profile for each layout and switches automatically when you change your default device. Watch the meters next to each game channel. If a row never moves, the game isn't sending that channel.

Default routes (assuming jacks 1 to 3 are left, right, center). New and reset profiles also start with Dayton TT25 pucks on jacks 1 and 2 and a BST-1 on jack 3. Change the presets per column to match your gear.

- **7.1:** Left = FL + SL. Right = FR + SR. Center = RL + RR + LFE at 60 Hz.
- **5.1:** Left = FL + SL. Right = FR + SR. Center = LFE + 50% SL + 50% SR at 60 Hz.
- **Stereo:** Left = FL. Right = FR. Center = 50% of each at 60 Hz.

Click **Reset this profile** to go back to these.

**Headset tip:** Turn on Windows Sonic for Headphones (or your headset's virtual 7.1). The game then renders surround, and the shakers get directional cues. Set Game Layout to 7.1 manually if Auto shows Stereo.

## Troubleshooting

- **"Process loopback activation failed"**: You're on an older Windows build. Update Windows.
- **"Waiting for StarCitizen.exe"** while playing: Check the Game Process box says `StarCitizen`. Click Refresh.
- **Nothing on the rear rows on 5.1**: Expected. Windows 5.1 has one surround pair, and it lands on SL/SR.
- **Exclusive mode fails**: Use Shared. Latency difference is about 10 ms. You won't feel it.
- **Buzzing at high gain**: The soft clipper is engaging. Lower gain or the number of channels summed into that output.

## Architecture

```
StarCitizen.exe
   |  process loopback (Windows resamples to the X4 rate)
ProcessLoopbackCapture  -> normalizes to 8 slots: FL FR C LFE RL RR SL SR
   |
BufferedWaveProvider    -> drift trim keeps latency near 40 ms
   |
ChannelRouter           -> matrix sum, 24 dB/oct low pass, gain 0-200%, soft clip, test tone
   |
SampleToBytesProvider   -> float or int PCM for the device
   |
WasapiOut (X4)
```

| Folder | Contents |
|---|---|
| `Audio/Interop` | COM declarations for process loopback (NAudio doesn't support it) |
| `Audio` | Capture, router, engine, format helpers |
| `Audio/Dsp` | Biquad and Linkwitz-Riley low pass |
| `Services` | Device and process lists, settings, default profiles |
| `ViewModels` | MVVM layer |
