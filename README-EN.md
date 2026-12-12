# Plain Craft Launcher Unbound Edition

[简体中文](README.md) | **English** | [繁體中文](README-ZH_TW.md)

<div align="center">

<img src="Plain Craft Launcher 2/Images/icon.ico" alt="Logo" width="80" height="80">

**A modified launcher based on [PCL CE](https://github.com/PCL-Community/PCL-CE)**

Lift restrictions · Restore all themes · Bring back easter eggs · Restore multiplayer & portable server hosting

[![Build](https://github.com/hans9999-star/PCL-Unbound/actions/workflows/build.yml/badge.svg)](https://github.com/hans9999-star/PCL-Unbound/actions/workflows/build.yml)
![GitHub Release](https://img.shields.io/github/v/release/hans9999-star/PCL-Unbound?label=release&style=flat-square)

</div>

---

## What is this

This is a launcher rebuilt on top of [PCL CE](https://github.com/PCL-Community/PCL-CE), the community edition of the Minecraft launcher Plain Craft Launcher.

For maintenance and compliance reasons, upstream PCL CE removed some features of the original PCL and added regional restrictions to others. This project removes those restrictions, brings back the original themes, easter eggs and multiplayer, and on top of that fills in server-related capabilities that upstream never had.

**Only restores and adds functionality — it does not change the launcher's existing core capabilities.**

## Changes

### Lifting restrictions

| Item | Description |
|---|---|
| Regional restrictions | Removed country/region based feature blocks across 15 call sites: Minecraft download, file repair, loader installation, modpack installation, repair, reset |
| Genuine copy prompts | Removed the forced demo mode — any account type can launch directly; the genuine-purchase prompt only appears after 10000 cumulative launches |
| Offline profiles | Removed the "must sign in with a genuine account before creating other profiles" restriction |
| Single-instance limit | Multiple launchers can now run at once |

### Removing donation-related content

- Launch-count based donation prompts
- The "Blue Predicament / Get official snapshot" panel in Settings
- Donation links aimed at PCL CE in the About page (the original author's sponsor button remains in first place)
- The post-update community edition notice dialog
- The CE notice card on the home page

### Restoring all themes

| Item | Description |
|---|---|
| Theme count | 4 → 15, numbered to match the original `UiLauncherTheme` (0–14) |
| Picker UI | Restored the original 3×5 grid layout; all themes selectable by default, no unlocking required |
| Theme background images | 10 `Themes/{number}.png` extracted from official PCL, layered onto the title bar per the original logic (the red ribbon with Mojang icon) |
| Multicolor themes | 滑稽彩 (Funny Color) and 欧皇彩 (Lucky Color) cycle their colors over time |
| Custom colors | Hue / saturation / brightness sliders |

Theme list:

| Regular | Hidden | Others |
|---|---|---|
| 龙猫蓝 (Dragon Cat Blue) | 玄素黑 (Mystic Black) | 秋仪金 (Autumn Gold) |
| 甜柠青 (Sweet Lime) | 滑稽彩 (Funny Color) | 活跃橙 (Active Orange) |
| 小草绿 (Grass Green) | 铁杆粉 (Iron Pink) | 跳票红 (Delay Red) |
| 菠萝黄 (Pineapple Yellow) | 神秘紫 (Mystic Purple) | 极客蓝 (Geek Blue) |
| 橡木棕 (Oak Brown) | 欧皇彩 (Lucky Color) | Custom |

> Dragon Cat Blue keeps the CE color parameters `(hue 255, brightness 0, chroma -0.2)` unchanged.

### Personalized themes

Extended upstream's single hue/saturation/brightness scheme:

- **Separate light and dark custom values** — each applies when switching light/dark mode (upstream has only one set, which is semantically broken when mixing light and dark)
- **Custom title image**: replace the top title image with your own, taking priority over built-in theme backgrounds
- **Custom background image**: use your own image as the main UI background, falling back to gradient or solid color on failure
- **Theme files**: save "light/dark colors + title image + background image" as a theme, with apply, delete, export zip and import zip

Theme files live in `PCL/Theme/{theme name}/` and contain `theme.json` plus optional images. Images are copied into the theme folder, so exported themes work directly on other machines.

### Restoring "千万别点" (Never Click)

The classic easter egg in the toolbox, recreated 1:1 from the official PCL decompiled source:

- Randomly draws from 8 effects with a chance of **stacking further effects** (a `while` loop, not a single check)
- Effects include: blinding white, true funny color, mirrored UI, zoomed fullscreen, shrink, infinite rotation, infinite orbiting pan, opening a video
- Shows an epilepsy warning first when drawing blinding white; cancel hides the button
- Always gives the final "PCL's author will not handle..." warning no matter what is drawn
- Hides the button afterwards (same as the original)

### Restoring multiplayer

Upstream removed multiplayer; this project restores it following PCL2 2.11.2's UI:

- Top-level "联机" (Multiplayer) tab with three cards: "Create Room / Join Room / Local Server"
- `LobbyService` auto-start restored; EasyTier runs in `no-tun` mode (no administrator privileges needed)
- Restored the 2.11.2 completion page: invite code, IP and port in separate columns with one-click copy

### Portable server hosting

Upstream has no server capability at all; this project adds a complete local server workflow:

| Capability | Description |
|---|---|
| Server types | Vanilla / Paper (plugins) / Fabric (mods) / Forge / NeoForge |
| Version selection | Independent of game instances; any version can be chosen freely |
| One-click hosting | Auto-downloads the server when missing, writes `eula.txt` and `server.properties`, launches with the launcher's detected Java |
| Built-in console | Live output + command input (`stop` / `list` / `op` etc.), scrollable with the wheel |
| Share to lobby | One-click publish to the multiplayer lobby once the server runs; friends enter the invite code to join |

Forge and NeoForge use the official installer flow: download the installer → run `--installServer` with the server folder as working directory → take launch arguments from the generated `win_args.txt`. NeoForge's official maven is unreachable in China, so the bmclapi mirror is used instead.

### Mod / plugin management

The "Content Management" on the server page directly reuses PCL's existing resource management and download pages rather than a separate crude list:

- **Local management**: search, filter, sort, multi-select bulk enable/disable/delete, open folder
- **Online download**: filtered by the server's loader and game version, sourced from Modrinth
- **Plugins as a separate category**: plugins sit alongside mods as an independent entry, only visible when managing server plugins
- **Server filtering**: server mod management only lists resources whose `server_side` is required/optional, keeping client-only mods out

> CurseForge has no `server_side` field and cannot filter client mods, so server scenarios use Modrinth only.

### AI crash log analysis

The built-in crash analysis is table-based; crashes not covered by its rules end up as just "unknown error". In that case the crash window gains an "Let AI analyze" button:

- Sends the log to an OpenAI-compatible endpoint for another pass, keeping only the tail when the log is too long
- The endpoint is configured in **Settings → Launcher → Miscellaneous → AI crash log analysis**, left empty by default (disabled); point it at any OpenAI-compatible service yourself
- A 401 response pops up a dialog to enter a Key and retries automatically; a malformed model name (400) asks the user for the model name
- A progress window is shown during analysis (PCL dialog look + 镭子 loading animation + elapsed seconds + cancel)

### In-game overlay panel

Once the game is running, press `Shift+Tab` to overlay a panel directly on the game screen without switching back to the launcher:

| Tab | Content |
|---|---|
| Search | Built-in wiki search + the current instance's panorama (identified by instance version) |
| Notes | Quick notes, saved per instance |
| Console | Instance runtime log |
| Shortcuts | Common actions and quick commands |

The panel is an independent always-on-top window that follows the game window, tracking its position and size in real time. To avoid typing being interrupted by the game, the launcher disables the game's "pause on lost focus" before launching (only changing the `pauseOnLostFocus` key in `options.txt`). If the game window is minimized when the hotkey is pressed, the game window is restored first, then the panel opens.

### Launcher-managed borderless fullscreen

The game's built-in fullscreen is "borderless + covers the whole display", which triggers Windows **Independent Flip** and bypasses the desktop compositor — the overlay has no drawing path then (the panel appears to be open but invisible; pressing `Win` makes the screen "blink black").

This project moves fullscreen into the launcher:

- **F11 is taken over by the launcher** (a `RegisterHotKey` global hotkey), so the game never receives F11 and cannot enter its built-in fullscreen
- The launcher sets the game window to **borderless**, sized to the work area but **deliberately 1 pixel smaller than the display** — that way it does not "cover the whole display", Independent Flip is not triggered, DWM keeps compositing, and the overlay always works
- The original window style and position are fully saved; pressing F11 again restores them

> Why "1 pixel smaller" instead of just the work area: when the taskbar is set to auto-hide, the work area equals the whole screen and would still hit Independent Flip.

Set `ToolF11BorderlessFullscreen` in the config to disable this takeover (F11 returns to the system).

### Single instance & adopting running games

- The launcher uses a named mutex to ensure **only one launcher instance at a time**; starting it again brings the existing window to the front instead of opening another
- On startup it scans command lines via WMI to **identify already-running Minecraft processes and adopt them** (including games not launched by this launcher), so the overlay can find the game window; matching prefers instance paths and uses longest-path-first matching to avoid `1.21` mismatching `1.21-Fabric`
- This is only "identification" — **it does not affect multi-launching**, the launch button can always be used to start another instance

## Comparison with upstream

| Feature | Upstream PCL CE | This project |
|---|---|---|
| Regional restrictions | Yes | No |
| Genuine purchase prompt | Every non-genuine launch | Only after 10000 cumulative launches |
| Theme count | 3–4 | 15 |
| Theme unlocking | Requires sponsorship/conditions | All open |
| Theme background images | None | Yes (10 images) |
| Custom themes | Single color scheme | Separate light/dark + custom title/background images + theme files |
| 千万别点 easter egg | None | Yes |
| Multiplayer | None | Yes (plus local server hosting) |
| Server management | None | Yes (mods / plugins) |
| AI crash analysis | None | Yes |
| Multi-launching | Not allowed | Allowed |
| In-game overlay panel | None | Yes (`Shift+Tab`) |
| Fullscreen mode | Game built-in (overlay unusable) | Launcher-managed borderless fullscreen |
| Single instance | None | Yes (and adopts running games) |

## Building

### Requirements

- **.NET 10 SDK** ([download](https://dotnet.microsoft.com/download/dotnet/10.0))
- Windows 10 1809 (17763) or later

> Note: the .NET 10 SDK must be **10.0.400 or later**. The project references `Microsoft.CodeAnalysis.CSharp 5.6.0`, which needs Roslyn 5.6+, while SDK 10.0.100 ships Roslyn 5.0 — that fails to load the source generators and produces a flood of `CS9248` errors.

### Command-line build

```powershell
# Restore dependencies
dotnet restore "Plain Craft Launcher 2/Plain Craft Launcher 2.csproj" -p:Platform=x64

# Build
dotnet build "Plain Craft Launcher 2/Plain Craft Launcher 2.csproj" -c Release -p:Platform=x64

# Publish as a single-file self-contained exe
dotnet publish "Plain Craft Launcher 2/Plain Craft Launcher 2.csproj" `
  -c Release -p:Platform=x64 -o ./publish --self-contained
```

The output is `./publish/Plain Craft Launcher 2.exe` (about 187 MB, bundles the .NET 10 runtime; nothing else to install).

> Keeping the output file name as `Plain Craft Launcher 2.exe` is deliberate: every pack URI in the project (`pack://application:,,,/Plain Craft Launcher 2;component/Images/...`) hardcodes the assembly name, and changing `AssemblyName` breaks loading of all images and XAML resources. The exe distributed to users is renamed after publishing.

### Direct download

Go to [Releases](https://github.com/hans9999-star/PCL-Unbound/releases) for the latest build.

## About the launcher's update feature

This project's updater points at this repository's GitHub Releases. The launcher reads:

```
https://api.github.com/repos/hans9999-star/PCL-Unbound/releases/latest
```

So a Release must be published here to trigger update prompts. The CI workflow handles building and publishing automatically.

## Project structure

```
PCL.Core/                      Core library (config, network, Minecraft, UI themes, etc.)
PCL.Core.SourceGenerators/     Source generators (config properties, lifecycle)
PCL.Core.Test/                 Unit tests
Plain Craft Launcher 2/        Main program (WPF)
├── Images/Themes/             Theme background images (extracted from official PCL)
├── Modules/                   Business modules
│   ├── Minecraft/ModServerHost.cs     Server download & launch
│   ├── Minecraft/ModServerContent.cs  Server content management target
│   └── UI/Theme/ModThemeFile.cs       Theme file read/write
├── Pages/                     Pages
└── Resources/hints/           Launch hint texts
```

Runtime data (not in the repository):

```
PCL/Theme/{theme name}/        User-saved themes
PCL/Server/{type}-{version}/   Server files (mods/ or plugins/, world, config)
```

## License

This project's licensing is inherited from upstream:

- The `Plain Craft Launcher 2/` directory uses the [PCL Distribution Limited License](Plain Craft Launcher 2/LICENCE)
- All other directories use [Apache License 2.0](LICENSE)

**Important**: the PCL Distribution Limited License requires third-party modifications to:

1. Clearly state this is a third-party derivative of PCL
2. Start the name with `Plain Craft Launcher (PCL)` and append a suffix clearly indicating third-party modification
3. Give 龙腾猫跃 (LTCat)'s attribution and sponsorship link in first place on the About page
4. Keep the Minecraft genuine-purchase prompt (this project shows it after 10000 cumulative launches)
5. Not include features similar to PCL's sponsorship unlocks (this project has removed all theme restrictions)

This project has made its best effort to comply with the above terms. **Please use and distribute it in compliance with the license.**

## Acknowledgments

- [龙腾猫跃 (LTCat)](https://github.com/Meloong-Git/PCL) — original author of PCL
- [PCL Community](https://github.com/PCL-Community/PCL-CE) — PCL CE community edition
- And all developers who have contributed to PCL and PCL CE

This project has no affiliation with 龙腾猫跃 or PCL-Community. Do not report issues to the upstream repositories.

## Disclaimer

This project is for learning and communication only. Users bear all consequences of using it. Please support genuine Minecraft.
