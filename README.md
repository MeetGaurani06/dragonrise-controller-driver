# DragonRise Controller Driver

**Turns a cheap DragonRise USB gamepad (`VID_0079 PID_0006`) into a native Xbox controller on Windows, with working rumble.**

No ViGEmBus. No x360ce. No program running in the background. Install once, plug the controller in, and play.

| | |
|---|---|
| **Works on** | Windows 11, 64-bit (x64) |
| **Controller** | DragonRise chip, USB ID `0079:0006`, sold as UCOM and under many other names |
| **Driver type** | User mode (UMDF 2). No kernel code of its own |
| **Licence** | [MIT](LICENSE) |

![The installer window](docs/images/installer.png)

---

## Contents

1. [Why this exists](#why-this-exists)
2. [Features](#features)
3. [Is my controller supported?](#is-my-controller-supported)
4. [Install](#install)
5. [Using the controller](#using-the-controller)
6. [Rumble settings](#rumble-settings)
7. [Uninstall](#uninstall)
8. [Security: what installing changes](#security-what-installing-changes)
9. [Troubleshooting](#troubleshooting)
10. [FAQ](#faq)
11. [How it works](#how-it-works)
12. [Controller protocol](#controller-protocol)
13. [How the rumble was tuned](#how-the-rumble-was-tuned)
14. [Project layout](#project-layout)
15. [Building from source](#building-from-source)
16. [Testing](#testing)
17. [Changing the button layout or rumble](#changing-the-button-layout-or-rumble)
18. [The first version (legacy)](#the-first-version-legacy)
19. [Known limits](#known-limits)
20. [Credits and licence](#credits-and-licence)

---

## Why this exists

Many low-cost "PC USB" gamepads use the same DragonRise chip. Plug one in and Windows says everything is fine,
yet most modern games ignore it, and the vibration motors never move.

The controller is not broken. There are two ways for a Windows game to read a gamepad:

| | DirectInput | XInput |
|---|---|---|
| **Age** | Older | Newer |
| **Used by** | Older games | Most modern games |
| **Buttons are called** | "Button 1", "Button 2"... | A, B, X, Y, LB, RB... |
| **This controller supports it** | Yes | **No** |

The pad only speaks the old language. This driver translates, so Windows and games see an Xbox controller instead.

The usual fix is a tool such as x360ce, or an app built on ViGEmBus. Those need extra software installed or running.
This project does the job in the device driver itself, so there is nothing to start and nothing to configure per game.

## Features

- **Native XInput.** Games see one Xbox controller. The original DirectInput device disappears, so there are no double inputs.
- **Working rumble**, tuned by hand on a real controller.
- **Rumble strength slider** from Off to MAX, stored by the driver and applied instantly.
- **Nothing in the background.** Windows loads the driver when you plug the controller in.
- **One-file installer** with everything inside, including a full uninstall.
- **User-mode driver.** It runs in an isolated Windows host process, so a bug in it is far less likely to crash the PC than one in a kernel driver.
- **No test-signing mode.** You don't have to turn off Windows' driver signature checks.

## Is my controller supported?

It is if its USB ID is `VID_0079` and `PID_0006`. To check:

1. Plug the controller in.
2. Open **Device Manager** and expand **Human Interface Devices**.
3. Double-click **USB Input Device**, open the **Details** tab and choose **Hardware Ids**. If there are several, check each one.
4. Look for `USB\VID_0079&PID_0006`.

Or run this in PowerShell. If it prints a line, your controller matches:

```powershell
Get-PnpDevice -PresentOnly | Where-Object InstanceId -like 'USB\VID_0079&PID_0006*'
```

> [!NOTE]
> Many factories use this chip and ID, and they do not all wire it the same way. This driver was developed on one
> UCOM-branded pad. Another pad with the same ID should be recognised, but some buttons could be swapped or the rumble could
> feel different. See [Changing the button layout or rumble](#changing-the-button-layout-or-rumble).

### Requirements

- Windows 11, 64-bit, on an Intel or AMD processor. Developed and tested on Windows 11 build 26300.
- The installer also allows Windows 10 version 2004 or later, but **that has not been tested**.
- **Secure Boot and Memory Integrity were off** on the test PC. The driver has no kernel code, so they are not expected to block it, but
  that has not been confirmed. Please don't turn them off just for this driver.
- ARM and 32-bit Windows are not supported.
- Administrator rights, for installing and uninstalling only.

## Install

1. Download `DragonRiseSetup.exe` from the [Releases page](../../releases).
2. Double-click it and approve the administrator prompt.
3. Click **Install** and wait for `Installed.` in the log box.
4. Plug the controller in and press **ANALOG** so its light turns on.

That's all. A restart is normally not needed.

> [!IMPORTANT]
> Windows SmartScreen may say **"Windows protected your PC"**, because the file is not signed by a registered company.
> If you trust this project, click **More info → Run anyway**. If you would rather not trust a downloaded file, you can
> [build it yourself](#building-from-source).

### What the installer does

1. Checks for 64-bit Windows and the Windows components it needs.
2. Adds the driver's certificate to this PC's trusted lists ([why](#security-what-installing-changes)).
3. Adds the driver with Windows' own `pnputil` tool.
4. Copies the settings window to `C:\Program Files\DragonRise Controller`.
5. Creates a Start menu shortcut and an entry under **Settings → Apps → Installed apps**.

If a first-time install fails at any step, everything it added is removed again.

### Command line

| Command | What it does |
|---|---|
| `DragonRiseSetup.exe` | Opens the window |
| `DragonRiseSetup.exe /install /quiet` | Installs without a window |
| `DragonRiseSetup.exe /uninstall` | Opens the window and asks to uninstall |
| `DragonRiseSetup.exe /uninstall /quiet` | Uninstalls without a window |
| `... /quiet /log C:\path\log.txt` | Also writes the log to a file |

Exit codes: `0` success, `1` failed, `2` another copy is already running.

## Using the controller

**Keep the ANALOG light on.** With it off, the controller switches to a digital mode where the sticks do not work properly.

| On the controller | In games |
|---|---|
| **1** (top) | Y |
| **2** (right) | B |
| **3** (bottom) | A |
| **4** (left) | X |
| Upper left / upper right shoulder | LB / RB |
| Lower left / lower right shoulder | LT / RT |
| SELECT / START | Back / Start |
| Left / right stick click | LS / RS |
| D-pad and both sticks | The same |

The lower shoulder buttons are plain on/off switches on this controller, so LT and RT are always fully pressed or fully
released. There is no Xbox (Guide) button.

### Tested with

- Hollow Knight: Silksong, played locally
- Marvel's Spider-Man: Miles Morales, streamed through Moonlight
- A browser-based controller tester

## Rumble settings

![The settings window](docs/images/settings.png)

Open **DragonRise Controller Settings** from the Start menu. You only need it to change something. The driver remembers the setting.

| Slider | Strong rumble | Weak rumble |
|---|---|---|
| **Off** | None | None |
| **50%** | About half power | Gentle |
| **100%** (default) | Full power | About half power |
| **MAX** (300%) | Full power | About half power |

- Weak rumble is always **50% of strong rumble**, at every setting.
- Above 100%, full-strength effects cannot get stronger, but **faint effects in games are boosted**.
- Changes apply at once, even during a rumble.

## Uninstall

Use either one:

- **Settings → Apps → Installed apps → DragonRise Controller Driver → Uninstall**
- Run `DragonRiseSetup.exe` and click **Uninstall**

This removes the driver, its certificate, the settings window and the shortcut, and puts Windows' standard driver back.

## Security: what installing changes

Please read this before installing. It applies to any home-made Windows driver.

**Windows only installs signed drivers.** Commercial drivers are signed through Microsoft, which needs a registered company and
paid certificates. This project uses a **self-made certificate** instead, so your PC has to be told to trust it. The installer adds
it to two machine-wide lists: *Trusted Root Certification Authorities* and *Trusted Publishers*.

**The risk:** a PC that trusts a certificate accepts anything signed with it. These steps keep that risk small:

- The certificate is limited to **code signing**. It cannot vouch for websites and cannot issue other certificates.
- Its **private key was deleted right after signing** and was marked as non-exportable. Nothing else can be signed with it. You can see
  this in [`scripts/sign-driver.ps1`](scripts/sign-driver.ps1).
- Uninstalling **removes the certificate** from both lists.

You still have to take the key deletion on trust. If you don't want to, build the driver yourself. The scripts then create a certificate
that only ever existed on your own PC.

To see the certificate on your PC:

```powershell
Get-ChildItem Cert:\LocalMachine\Root, Cert:\LocalMachine\TrustedPublisher | Where-Object Subject -like 'CN=DragonRise Controller Driver*'
```

The certificate used for the package in [`driver/signed`](driver/signed) has this thumbprint:

```text
8D7FD7D4E4FB61C6AB0C917AA1D53213750EF055
```

The driver and installer make no network connections and collect no data.

**Anti-cheat:** this is a normal Windows device driver that does not touch games. It has not been tested with anti-cheat systems, and
some may object to unusual drivers. Use it with competitive online games at your own risk.

## Troubleshooting

Start with **DragonRise Controller Settings**. The line at the top tells you a lot:

| Message | Meaning | What to do |
|---|---|---|
| **Controller connected** | The driver is working | If a game still ignores the pad, see the table below |
| **Controller not found** | The pad is unplugged or the driver is not installed | Replug it, try another USB port, then reinstall |
| **Driver loaded, but the Xbox type pad could not start (0x...)** | Windows refused the virtual gamepad | Restart Windows, then reinstall. If it stays, [report the code](../../issues) |
| **Driver loaded, but input is not getting through (0x...)** | The pad is read, but reports are rejected | Unplug and replug. If it stays, [report the code](../../issues) |

| Problem | Try this |
|---|---|
| A game doesn't see the controller | Plug it in **before** starting the game. Check that the game supports Xbox controllers |
| Sticks don't work, or act like the D-pad | Press **ANALOG** so the light is on |
| Wrong buttons in a Steam game | Right-click the game → **Properties → Controller** and turn off **Steam Input** |
| No rumble in one game | Turn vibration on in that game's settings, then use the test buttons in the settings window |
| No rumble anywhere | Make sure the slider is not at **Off** |
| The installer says **LAST STEP: unplug the controller** | Another program was holding the pad. Unplug it and plug it back in |
| It stopped working after installing | Close programs that use gamepads (browsers, launchers, streaming apps), then replug |
| It stopped working after a big Windows update | Run `DragonRiseSetup.exe` and click **Reinstall** |
| Buttons work in Moonlight, but not rumble | The streaming PC has to send rumble back. Check that PC and the game's vibration setting |

**Check that the driver is running** (PowerShell). A healthy setup lists `DragonRise USB Gamepad (Xbox mode)` and
`XINPUT compatible HID device`, both with status `OK`:

```powershell
Get-PnpDevice -PresentOnly | Where-Object InstanceId -match 'VID_0079&PID_0006|VID_045E&PID_02FF' | Select-Object Status, FriendlyName
```

**When reporting a problem,** include your Windows version (`winver`), the message from the settings window, the output of the command
above and the installer's log text. Check the text for personal details before posting it.

## FAQ

**Will it work with every game?**
It should work with games that support Xbox controllers. It cannot add controller support to a game that has none.

**Do I need ViGEmBus or x360ce?**
No. If you installed them only for this controller, you no longer need them on this PC. Other programs might still use ViGEmBus.

**Does it affect my other controllers?**
No. The driver only attaches to USB devices with the ID `0079:0006`.

**Why does Windows show an Xbox One controller?**
Because that is the type of controller Windows' built-in XInput support knows how to handle. See [How it works](#how-it-works).

**Can I use the controller in another USB port?**
Yes. Windows loads the driver there too. If the rumble slider goes back to 100%, set it again.

**Can I use two of these controllers?**
Each one should get its own driver instance, but this has not been tested. The settings window only talks to the first one it finds.

**Does it add input lag?**
The controller sends 125 reports a second and the driver forwards each one as it arrives. Lag has not been measured with lab equipment,
but none was noticed in play.

**Why are some files called `ucomxpad`?**
The pad it was developed on is branded UCOM, and the driver kept its first internal name.

## How it works

The driver is a translator that sits between the USB port and Windows' own Xbox support:

```mermaid
flowchart TD
    A["Controller<br/>USB 0079:0006"] -->|"raw USB reports, 125 per second"| B["ucomxpad.dll<br/>this driver, user mode"]
    B -->|"Xbox One style reports"| C["vhf.sys<br/>Windows Virtual HID Framework"]
    C -->|"HID\VID_045E&PID_02FF&IG_00"| D["xinputhid.sys<br/>Windows' Xbox support"]
    D -->|XInput| E["Games"]
    E -.->|rumble| D
    D -.->|rumble report| C
    C -.-> B
    B -.->|"motor commands"| A
```

Only `ucomxpad.dll` belongs to this project. Every other part ships with Windows.

1. **Windows loads the driver** for `USB\VID_0079&PID_0006` in place of the standard `HidUsb` driver.
2. **The driver reads the pad** over USB with a continuous reader.
3. **It creates a virtual gamepad** through the Virtual HID Framework, using the report format of an Xbox One controller.
4. **Windows recognises it.** The hardware ID contains `VID_045E&PID_02FF&IG_00`, which Windows' own `xinputhid.inf` matches, so
   `xinputhid.sys` attaches and offers the pad to games through XInput.
5. **Rumble travels back** the same way. The driver turns it into the chip's own motor commands.

### Why user mode?

A kernel driver needs a Microsoft-approved signature on modern Windows. A user-mode driver runs in Windows' `WUDFHost.exe`, and in
testing Windows accepted it with a locally trusted certificate, without test-signing mode.

### Rumble safety

- USB writes happen on a separate work item, and only the newest request is sent, so a late "stop" cannot get lost behind older ones.
- Every rumble has an expiry time. If a game crashes mid-rumble, the motor stops when it runs out.
- A running motor is refreshed once a second. Failed writes are retried.
- The motor is told to stop when the device is powered down.

## Controller protocol

Useful if you want to support this pad on another system, or have a similar one.

### Input report (8 bytes from the pad)

| Byte | Meaning |
|---|---|
| 0 | Left stick X: `00` left, `80` centre, `FF` right |
| 1 | Left stick Y: `00` up, `80` centre, `FF` down |
| 2 | Not used |
| 3 | Right stick X |
| 4 | Right stick Y |
| 5, low half | D-pad: `0` up, then clockwise to `7` up-left. `F` = released |
| 5, high half | `10` = 1 (top), `20` = 2 (right), `40` = 3 (bottom), `80` = 4 (left) |
| 6 | `01` LB, `02` RB, `04` LT, `08` RT, `10` Select, `20` Start, `40` left stick click, `80` right stick click |
| 7 | Not used |

At rest the pad sends `80 80 00 80 80 0F 00 00`.

### Rumble commands (7 bytes to the pad)

| Command | Bytes |
|---|---|
| Set motors | `51 00 BB 00 MM 00 00` (`MM` = main motor, `BB` = boost) |
| Start | `FA FE 00 00 00 00 00` |
| Stop | `F3 00 00 00 00 00 00` |

"Set motors" must be followed by "Start". On the tested pad, setting the motors alone did nothing.

### Report sent to Windows (17 bytes)

| Bytes | Meaning |
|---|---|
| 0-7 | Left X, left Y, right X, right Y, 16-bit each |
| 8-11 | Left and right trigger, 10-bit each |
| 12-13 | Ten buttons: A, B, X, Y, LB, RB, Back, Start, LS, RS |
| 14 | D-pad: `1` up, then clockwise to `8`. `0` = released |
| 15 | Guide button (never pressed) |
| 16 | Battery (always reports wired) |

## How the rumble was tuned

On other DragonRise pads the two motor bytes drive two motors. This one behaves differently, so twelve commands were played and rated by hand:

| Main | Boost | How it felt |
|---|---|---|
| `FF` | `FF` | **Strong** |
| `FF` | `00` | Medium |
| `7F` | `00` | Weak, barely noticeable |
| `0F` | `0F` | Nothing |
| `00` | `0F` | Nothing |
| `FF` | `0A`, without "Start" | Nothing |

What that shows:

- **Boost does nothing by itself.** It only adds to a running main motor. There is no way to run a weak motor alone.
- **The main motor has a dead zone.** It moved at `7F` but not at `0F`.

So the driver combines both of a game's motor values into one level from 0 to 255:

```text
strong = min(255, game_strong * slider)
weak   = min(255, game_weak   * slider)
level  = min(255, strong + weak / 2)          weak is always half of strong

main   = 127 + level * 128 / 255              starts just above the dead zone
boost  = (level - 127) * 255 / 128            only for the upper half, otherwise 0
```

Effects too faint to feel (a combined value below 8) are skipped. All twelve ratings are in
[`docs/rumble-results.txt`](docs/rumble-results.txt). The tool used is [`legacy/RumbleLab.cs`](legacy/RumbleLab.cs).

## Project layout

```text
driver/                  The driver
  driver.c                 USB, virtual gamepad, rumble timing, settings
  pad.h                    Pure translation logic: buttons, sticks, rumble maths, HID descriptor
  public.h                 Interface between the driver and the settings window
  ucomxpad.inf             Tells Windows how to install the driver
  signed/                  Ready-to-install signed package and its public certificate
settings/Settings.cs     Rumble settings window
installer/               One-file installer
  Setup.cs                 Install, uninstall and the window
  UsbPort.cs               Restarts the controller's USB port when another program is holding it
  app.manifest             Asks for administrator rights
shared/Native.cs         Win32 helpers used by several programs
tests/                   Automatic tests
scripts/                 Build and signing scripts
legacy/                  First version, based on ViGEmBus
docs/                    Screenshots and rumble test results
```

> [!WARNING]
> Do not edit the files in `driver/signed`. The signature covers their exact bytes, and changing a single line ending breaks it.
> `.gitattributes` stops Git from converting them.

## Building from source

### Just the installer

This repacks the signed driver that is already in the repository. It needs nothing but Windows, because it uses the C# compiler
that ships with it:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
```

The result is `build\DragonRiseSetup.exe`.

### Everything, including the driver

**You need:**

1. **Visual Studio** with the **Desktop development with C++** workload and the **Windows SDK 10.0.26100**.
2. **Microsoft's driver kit (WDK)** as a NuGet package. It is about 106 MB and only needs unpacking:

```powershell
$v = '10.0.26100.6584'
Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.windows.wdk.x64/$v/microsoft.windows.wdk.x64.$v.nupkg" -OutFile wdk.zip
Expand-Archive wdk.zip C:\wdk
```

**Then run these in order:**

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-driver.ps1 -Wdk C:\wdk
```

```powershell
powershell -ExecutionPolicy Bypass -File scripts\sign-driver.ps1
```

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
```

| Script | What it does |
|---|---|
| `build-driver.ps1` | Compiles the driver, runs the logic tests, and checks the package with Microsoft's `InfVerif` and `Inf2Cat` |
| `sign-driver.ps1` | Creates a new certificate, signs the package, **deletes the private key**, and replaces the files in `driver\signed` |
| `build-installer.ps1` | Packs everything into one exe |

None of these scripts install anything or change what your PC trusts. Only the installer does that.

**After changing the driver,** raise `DriverVer` in `driver/ucomxpad.inf` and uninstall the old version before installing the new one.
Each signing makes a new certificate, and uninstalling with the **old** installer is what removes the old certificate.

## Testing

| Test | Needs | Checks |
|---|---|---|
| `build\tests\NativeTest.exe` | Nothing | The driver's logic against the hand-tuned first version: about 5 million rumble combinations, 65,536 button and stick reports, rumble parsing, and the HID descriptor |
| `build\tests\LiveCheck.exe` | Driver installed, controller plugged in and untouched | The whole chain through XInput: one pad visible, data flowing, no drift, rumble and stop, saved settings. **It vibrates the controller** |

`NativeTest` runs as part of `build-driver.ps1`. Run `LiveCheck` yourself after installing. It expects no other Xbox controller to be connected.

The full cycle of install, uninstall from the installed copy, and reinstall was tested on a real PC, including while another program was
holding the controller.

## Changing the button layout or rumble

Everything is in [`driver/pad.h`](driver/pad.h):

- **Buttons:** `PadTranslate`. Each line connects a bit from the pad to an Xbox button.
- **Stick dead zone:** `PadAxis`. The default ignores 6 steps out of 128 around the centre.
- **Weak rumble strength:** `PadLevel`. The `w / 2` is the 50%.
- **Motor curve:** `PadMotors`.

`NativeTest` compares the driver with `legacy/Core.cs`, so make the same change there, or the test will rightly fail.
Then [build everything](#everything-including-the-driver).

**To support a pad with a different USB ID,** also change the ID in `driver/ucomxpad.inf` and in `installer/UsbPort.cs`, and check that its
reports match the [protocol above](#controller-protocol).

## The first version (legacy)

The [`legacy`](legacy) folder holds the app this project started as. It reads the pad and feeds a virtual Xbox 360 controller created by
[ViGEmBus](https://github.com/nefarius/ViGEmBus).

| | Legacy app | Native driver |
|---|---|---|
| Needs ViGEmBus | Yes | No |
| Must stay open | Yes | No |
| Button setup wizard | Yes | No, change the source |
| Administrator rights | No, once ViGEmBus is installed | To install and uninstall |
| Adds a certificate | No | Yes |

It is kept because its setup wizard and live view help when examining similar pads, and because the tests use its logic as a reference. It
**cannot see the controller while the native driver is installed**. To build it:

```powershell
powershell -ExecutionPolicy Bypass -File legacy\build.ps1
```

## Known limits

- Triggers are on/off only. This is how the controller is built.
- Strong and weak rumble use the same motor command, so they differ in strength, not in character.
- No Guide button, motion sensors or battery level. The hardware has none.
- Tested on one controller and one PC.
- Windows 10, PCs with Secure Boot or Memory Integrity on, several controllers at once, and anti-cheat systems are untested.

## Credits and licence

- [DsHidMini](https://github.com/nefarius/DsHidMini) by Benjamin Höglinger-Stelzer showed that a user-mode driver can use Windows' own Xbox
  support, and published the report descriptor used here.
- The [Linux `hid-dr` driver](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-dr.c) documented this chip's rumble commands.
- [ViGEmBus](https://github.com/nefarius/ViGEmBus) made the first version possible.

Details are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Released under the [MIT Licence](LICENSE). It comes **without any warranty**: you install it at your own risk.

Not affiliated with Microsoft, Sony, DragonRise or any controller manufacturer.
