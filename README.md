# Display Profiles

**A display profile for each game. Your desktop settings back when you quit.**

Give Counter-Strike 2 a brighter image, use a different saturation level for VALORANT, and return to your everyday Desktop or Multimedia profile after the last game closes. Display Profiles switches settings on the selected display while it runs in the Windows system tray.

[Download for Windows x64](https://github.com/MDFKNGKukis/DisplayProfiles/releases/latest) · [Release notes](CHANGELOG.md) · [Report an issue](https://github.com/MDFKNGKukis/DisplayProfiles/issues/new/choose)

## Display compatibility

**Windows can detect a screen even when Display Profiles cannot change its settings.** The app reads the controls your display reports to the PC. Some options in the display's own menu may be unavailable.

- **External monitors, TVs and portable displays.** To change hardware settings such as brightness, contrast or RGB, the display must expose each control through [DDC/CI](https://learn.microsoft.com/en-us/windows/win32/monitor/monitor-configuration) and the connection must carry those commands. TVs and portable screens may expose few or no controls. Screen size alone does not determine compatibility.
- **Laptop screens.** Supported built-in panels can use Windows brightness and software color adjustments in SDR.
- **Graphics card settings.** On compatible NVIDIA or AMD outputs, you may still be able to adjust saturation without DDC/CI. This changes the picture sent by the PC and leaves the screen's own settings untouched.

**Check your screen.** Enable DDC/CI in the display menu if available, refresh the readings and open **Diagnostics**. To capture a profile, the app must be able to identify the screen uniquely and find at least one setting it can change.

![OLED home screen with a default Desktop profile and the five starter profiles](docs/screenshots/home.png)

## Try a starter profile

When Display Profiles finds a compatible screen, it creates five editable profiles for that display. Nothing changes until you preview or apply a profile. The starting values depend on the settings your display and graphics driver report.

| Profile | What to expect on compatible displays |
| --- | --- |
| FPS | A brighter picture with more color intensity for fast action. |
| MOBA | A smaller brightness boost and richer colors for the map and team markers. |
| Multimedia | Slightly less brightness with more contrast. |
| Reading | Lower brightness, softer colors and a warmer image on supported laptop panels. |
| Neutral | The baseline values used to create these profiles, including the original readings where available. |

Use **Preview** to try a profile for 15 seconds, or select its name to edit it. The back arrow returns to the previous tab and reverts unsaved preview changes. You can rename or remove profiles without having them created again on the next launch.

## Your first game rule

1. **Extract the full portable ZIP** from the [latest release](https://github.com/MDFKNGKukis/DisplayProfiles/releases/latest). Keep the folder together and open `DisplayProfiles.exe`. The .NET runtime is included.
2. **Choose your everyday settings.** Use **Neutral** or create a **Desktop** profile with the settings you want restored.
3. **Choose a game profile** on the same display. Start with **FPS** or **MOBA**, or create your own profile. Use the live sliders to tune brightness or color. Click **Save** to return to your current settings.
4. In **Rules & shortcuts**, choose your desktop profile under **Default profile**. Select **Add rule**, browse to the game's executable and choose its profile.
5. Set the trigger to **While running** and choose **Default profile** for when all rules stop matching. Save the rule and minimize Display Profiles.

**Enable rules** is on by default. Detection starts when you add your first rule. If you previously turned rules off, that choice is preserved.

![Rules for cs2.exe and VALORANT with Desktop selected as the default profile](docs/screenshots/rules.png)

| What you do | What happens |
| --- | --- |
| Launch a game with a matching rule | Its display profile takes effect after detection. |
| Alt+Tab out of the game | **While running** keeps its settings. Choose **Foreground only** if you want switching when focus changes. |
| Run two matching games | The highest priority wins. The foreground game breaks a tie. |
| Quit the last matching game | A matching battery rule takes over on laptops. If no rule matches, the last rule restores the default profile or the previous settings. |

Use the game's own executable. A launcher can stay open after you stop playing and keep a rule active. **Preferences → Start with Windows** makes automatic switching available after sign-in.

## Switch profiles by battery level

On a laptop, open **Rules & shortcuts → Battery → Add battery rule**. Choose a display profile and an inclusive range such as **0–20%**. A second range can start at **21%**. Ranges for the same display cannot overlap. **Only when unplugged** is on by default. Clear it to apply the rule while charging too.

Games and apps take priority. When they close, the app checks the current battery level. If no rule matches, the last active rule controls what gets restored. Minimize the app to keep rules and shortcuts running. You can restore the exit prompt under **Preferences → Ask before quitting**.

## Fine-tune your setup

![Editing a Counter-Strike 2 profile with live brightness and AMD saturation controls](docs/screenshots/editor.png)

- **Preview changes.** Try a saved profile for 15 seconds and keep or revert it. Optional smooth transitions apply to supported laptop brightness and SDR color controls.
- **Choose your controls.** Use Windows brightness on supported laptops and DDC/CI controls on compatible monitors. Check **NVIDIA saturation** to adjust Digital Vibrance from 0 to 100% or return to neutral at 50%. Compatible AMD outputs have **AMD Saturation**. Existing Digital Vibrance values are preserved.
- **Switch manually.** Use global shortcuts to apply a specific profile, cycle through profiles or return to your default.
- **Customize the interface.** New installations use the OLED theme with a black background and green accents. You can change either color or switch to Graphite, Porcelain or Copper. The app uses Spanish on Spanish-language Windows installations and English otherwise.

On a hybrid laptop, the GPU connected to the panel can differ from the GPU rendering the game. If external RGB controls are unavailable, some monitors unlock them when you turn off Game Mode and set Color Temperature to User. Refresh the readings after changing either setting.

Screenshots show the OLED theme with simulated hardware and example rules.

## Updates and local data

Display Profiles checks GitHub once each time the app starts, including in the system tray. **Update** turns your accent color when a newer stable release is available. Use **Check for updates** to refresh manually. Installation always requires confirmation. Compatible updates reuse the installed runtime.

Public builds check anonymously. If you used a private test build, exit it from the tray and extract the full public ZIP to a new folder. The public release series starts at **1.0**. Install this ZIP manually even if your test version showed a higher number.

Profiles, rules and history stay in `%LOCALAPPDATA%\DisplayProfiles`. Close the app before backing up this folder. Review diagnostic exports for identifying information before sharing.

[Update guide](docs/Updates.md) · [Security](SECURITY.md) · [Third-party notices](docs/Third-party.md)

## Support Display Profiles

If Display Profiles makes it easier to switch between games and your desktop, you can [**donate through PayPal**](https://www.paypal.com/ncp/payment/YPWW7MNW4SMMJ). Every feature is available without a donation.

You can also help by [reporting a compatibility issue](https://github.com/MDFKNGKukis/DisplayProfiles/issues/new/choose) with your monitor model and GPU. Please remove serial numbers and personal details from screenshots and logs.

[How the donation link works](docs/Support.md)

## Contributors

[MDFKNGKukis](https://github.com/MDFKNGKukis) created the project, defines how it works and tests it on real hardware. [OpenAI Codex](https://github.com/codex) contributed to the implementation, automated tests and documentation as an AI coding assistant.

## Build from source

On Windows x64, run the following from the repository root in Windows PowerShell.

```powershell
.\scripts\Build.ps1
```

The build script prepares a local .NET SDK, runs automated checks and writes the portable app to `dist/portable`. A signing key is only needed to produce signed update packages. See the [release guide](docs/Updates.md) for versioning and additional tests.
