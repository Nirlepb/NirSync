# NirSync — Master Build Plan (Resumable Blueprint)

> **Purpose:** Single source of truth for building **NirSync** in small, shippable pieces.
> If tokens run out or you switch accounts, open the workspace `C:\Users\nirle\.gemini\antigravity\scratch\NirSync`, read this file, find the next unchecked piece below, and paste the **Resume Prompt**.

---

## 1. Project Snapshot

- **What:** Windows desktop app (`.exe`) that plays one laptop's audio simultaneously on two output devices (Bluetooth + Bluetooth, Bluetooth + Wired/USB, or two USB DACs) with per-device delay, auto-sync via laptop mic, drift tracking, independent volume, and saved profiles.
- **Stack (matches original PDF plan, upgraded):**
  - **Runtime:** `.NET 8` (`net8.0` for libraries/tests, `net8.0-windows` for WASAPI/WPF)
  - **Audio engine:** `NAudio` (WASAPI loopback capture, WASAPI shared/event playback, MMDeviceEnumerator, device hot-plug notifications)
  - **UI:** `WPF` + `WPF-UI` (modern Windows 11 Fluent Design, dark mode, Mica/Acrylic) + `CommunityToolkit.Mvvm`
  - **Tests:** `xUnit`
  - **CI & Installer:** GitHub Actions + `Inno Setup` or `Velopack` (outputs `NirSync-Setup.exe`)
- **Workspace Path:** `C:\Users\nirle\.gemini\antigravity\scratch\NirSync`

### Current Machine Check (Dec 22, 2026)
- `git`: `2.51.0.windows.1` ✅
- `node`: `v24.15.0` ✅
- `python`: installed ✅
- `winget`: installed ✅
- `dotnet` SDK: **NOT installed yet** ❌ → Must install `.NET 8 SDK` in Piece 0.

---

## 2. Target Solution Architecture

```text
NirSync/
├── MASTER_PLAN.md                 # This file (progress + handoff)
├── README.md                      # Setup, usage, hardware compatibility table
├── .github/
│   └── workflows/
│       └── build.yml              # CI build, test, and artifact upload
├── NirSync.sln
├── src/
│   ├── NirSync.Core/              # Shared models, interfaces, settings, profiles, diagnostics (net8.0)
│   │   ├── Models/
│   │   │   ├── AudioDeviceInfo.cs
│   │   │   ├── PairProfile.cs
│   │   │   ├── SyncResult.cs
│   │   │   └── AppSettings.cs
│   │   ├── Interfaces/
│   │   │   ├── IAudioEngine.cs
│   │   │   ├── IDeviceService.cs
│   │   │   ├── ISyncService.cs
│   │   │   └── IProfileStore.cs
│   │   └── Services/
│   │       ├── JsonProfileStore.cs
│   │       └── DiagnosticReportBuilder.cs
│   │
│   ├── NirSync.Sync/              # Pure DSP & auto-sync math, zero hardware deps (net8.0)
│   │   ├── ChirpGenerator.cs      # Log-swept sine chirp (200 Hz–6 kHz)
│   │   ├── FftHelper.cs           # Radix-2 iterative FFT / inverse FFT
│   │   ├── DelayEstimator.cs      # FFT cross-correlation, peak SNR, sub-sample interpolation
│   │   ├── CalibrationMath.cs     # Multi-chirp median aggregation + outlier rejection
│   │   └── DriftTracker.cs        # Clock skew estimation (ppm) over time
│   │
│   ├── NirSync.Audio/             # WASAPI engine, ring buffers, resampling, hot-plug (net8.0-windows)
│   │   ├── LockFreeRingBuffer.cs  # Single-producer single-consumer float ring buffer
│   │   ├── DelayLineBuffer.cs     # Per-output millisecond delay buffer + smooth crossfade
│   │   ├── SoftLimiter.cs         # Prevents clipping / reconnect pops
│   │   ├── DeviceService.cs       # Lists active render/capture devices + hot-plug watcher
│   │   ├── DualAudioEngine.cs     # Capture -> Split -> Delay A/B -> Vol/Mute/Limit -> Output A/B
│   │   └── CalibrationRunner.cs   # Plays chirp on A then B, records via laptop mic, runs Sync math
│   │
│   ├── NirSync.Probe/             # Tiny CLI hardware tester (net8.0-windows)
│   │   └── Program.cs             # Lists devices, plays simultaneous test tones on A & B
│   │
│   └── NirSync.App/               # Modern WPF-UI desktop app (net8.0-windows)
│       ├── App.xaml(.cs)
│       ├── ViewModels/
│       │   ├── MainViewModel.cs
│       │   ├── SyncWizardViewModel.cs
│       │   └── DiagnosticsViewModel.cs
│       ├── Views/
│       │   ├── MainWindow.xaml
│       │   ├── SyncWizardDialog.xaml
│       │   └── DiagnosticsPage.xaml
│       └── Services/
│           └── TrayService.cs     # Minimize to tray + quick mute/volume/re-sync
│
└── tests/
    └── NirSync.Tests/             # xUnit tests (net8.0)
        ├── ChirpAndDelayTests.cs  # Synthetic delayed chirp recovery (±1 ms accuracy)
        ├── CalibrationMathTests.cs# Median + outlier rejection + SNR warning
        ├── DriftTrackerTests.cs   # Simulated ppm clock drift detection
        ├── RingBufferTests.cs     # Wrap-around, overflow, underflow safety
        └── ProfileStoreTests.cs   # JSON save/load/update round-trip
```

---

## 3. Progress Tracker

- [x] **Piece 0:** Install `.NET 8 SDK`, init git repo, scaffold solution + `.csproj` files + packages
- [x] **Piece 1:** Build `NirSync.Core` (models, interfaces, JSON profile store, diagnostics builder)
- [x] **Piece 2:** Build `NirSync.Sync` (log-chirp, FFT cross-correlation, median calibration, drift tracker) + unit tests
- [x] **Piece 3:** Build `NirSync.Probe` CLI + run real hardware dual-output check on this laptop *(PASSED on Intel® Wireless Bluetooth® with realme Buds Q2 Neo + OnePlus Nord Buds 2r at 48 kHz stereo!)*
- [x] **Piece 4:** Build `NirSync.Audio` DSP primitives (`LockFreeRingBuffer`, `DelayLineBuffer`, `SoftLimiter`) + unit tests
- [x] **Piece 5:** Build `NirSync.Audio` WASAPI engine (`DeviceService`, `DualAudioEngine`, hot-plug recovery, sample-rate conversion)
- [x] **Piece 6:** Build `CalibrationRunner` (auto-sync with laptop mic, explicit HFP/Bluetooth-mic guard, noise floor check)
- [x] **Piece 7:** Build `NirSync.App` (`WPF` dark Fluent UI, device pickers, delay slider + nudge buttons, dual meters, 3-step Sync Wizard, saved profiles, diagnostics page, tray icon)
- [x] **Piece 8:** Add GitHub Actions workflow, README, hardware compatibility template, and installer script (`.exe`)

---

## 4. Detailed Piece Breakdown

### Piece 0 — Environment & Solution Scaffold
- **Goal:** Working `.NET 8` toolchain, git repo, solution builds cleanly.
- **Tasks:**
  1. Install `.NET 8 SDK`: `winget install --id Microsoft.DotNet.SDK.8 -e --accept-package-agreements --accept-source-agreements`
  2. `git init` and add standard `.NET` `.gitignore`.
  3. Create `NirSync.sln` and all 6 projects (`Core`, `Sync`, `Audio`, `Probe`, `App`, `Tests`).
  4. Add NuGet packages:
     - `NirSync.Audio` & `NirSync.Probe`: `NAudio`
     - `NirSync.App`: `WPF-UI`, `CommunityToolkit.Mvvm`, `Hardcodet.NotifyIcon.Wpf` (or `WPF-UI` tray)
     - `NirSync.Tests`: `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`
  5. Wire project references.
- **Done when:** `dotnet build NirSync.sln` succeeds with 0 errors.

### Piece 1 — `NirSync.Core`
- **Goal:** Clean contracts and persistence so every other module can develop independently.
- **Files:** `AudioDeviceInfo`, `PairProfile`, `SyncResult`, `AppSettings`, `IAudioEngine`, `IDeviceService`, `ISyncService`, `IProfileStore`, `JsonProfileStore`, `DiagnosticReportBuilder`.
- **Key details:** Store profiles under `%LocalAppData%\NirSync\profiles.json` (injectable path for testing). Save `DeviceAId`, `DeviceBId`, friendly names, `DelayAMs`, `DelayBMs`, `VolumeA`, `VolumeB`, `LastSyncedUtc`.
- **Done when:** `dotnet build` passes.

### Piece 2 — `NirSync.Sync` + Tests
- **Goal:** Mathematically proven auto-sync & drift engine before touching audio hardware.
- **Files:** `ChirpGenerator`, `FftHelper`, `DelayEstimator`, `CalibrationMath`, `DriftTracker` + `ChirpAndDelayTests`, `CalibrationMathTests`, `DriftTrackerTests`.
- **Key details:**
  - Log-swept chirp (e.g. 200 Hz → 6000 Hz, 150 ms, Hann-windowed) — survives room echo and laptop mics way better than a plain beep.
  - Cross-correlation via FFT (O(N log N)) with parabolic sub-sample peak refinement and SNR metric (peak / noise RMS).
  - Median of 3–5 chirp measurements; flag low confidence if SNR < threshold.
  - Compare `arrivalA` vs `arrivalB`: delay the **faster** earpiece by `|arrivalA - arrivalB|`.
  - Mic input latency is identical for both earpieces, so it cancels out cleanly in the difference!
- **Done when:** `dotnet test` passes and synthetic delays (`0`, `17.5`, `42`, `138`, `265` ms + noise) recover within `±1.0 ms`.

### Piece 3 — `NirSync.Probe` (Hardware Reality Check!)
- **Goal:** Verify on *this exact laptop* whether two outputs (Bluetooth+Bluetooth, Bluetooth+Wired, etc.) can play simultaneously.
- **Files:** `src/NirSync.Probe/Program.cs`.
- **Behavior:**
  - Prints numbered list of all active Windows render & capture devices (flags Bluetooth / likely HFP vs A2DP).
  - Lets user pick Device A, Device B, and test delay (ms).
  - Plays alternating/simultaneous soft 440 Hz / 554 Hz test chimes to A and B at the same time.
  - Prints pass/fail diagnostics ready to paste into `README.md`.
- **Done when:** Probe runs on real devices and we confirm the routing behavior on Nirlep's laptop.

### Piece 4 — `NirSync.Audio` DSP Primitives + Tests
- **Goal:** Zero-allocation, glitch-free audio building blocks.
- **Files:** `LockFreeRingBuffer`, `DelayLineBuffer`, `SoftLimiter` + `RingBufferTests`.
- **Key details:**
  - SPSC ring buffer (power-of-two size or clean modulo with `Volatile.Read/Write`).
  - `DelayLineBuffer` supports live delay changes (`0–1000 ms`) with smooth linear crossfade so dragging the slider never clicks/pops.
  - `SoftLimiter` uses `tanh` soft-clipping to prevent sudden loud pops.
- **Done when:** `dotnet test` passes with wrap-around, delay change, overflow, and underflow tests.

### Piece 5 — `NirSync.Audio` Live WASAPI Engine
- **Goal:** Capture laptop audio once and stream it simultaneously to Device A and Device B with independent delay, volume, mute, balance, and live level meters.
- **Files:** `DeviceService`, `DualAudioEngine`.
- **Key details:**
  - Capture from chosen loopback source (e.g. VB-Cable / silent virtual endpoint so default speakers stay silent, or system loopback during testing).
  - Automatic `MediaFoundationResampler` / `WdlResamplingSampleProvider` when A, B, and capture sample rates differ (e.g., 44.1 kHz vs 48 kHz).
  - Independent `ISampleProvider` pipeline per earpiece: `RingBuffer -> DelayLine -> Gain/Mute/Balance -> SoftLimiter -> Meter -> WasapiOut`.
  - Subscribe to `IMMNotificationClient` so unplugging/reconnecting stops cleanly, raises a friendly status event, and never crashes.
  - Expose RMS/peak levels for UI meters + total added latency estimate.
  - Optional: set audio thread priority cleanly (`Avrt.dll` MMCSS `"Pro Audio"`).
- **Done when:** Playing YouTube/Spotify/local audio routes to both Device A and Device B and live delay slider shifts timing cleanly without crashes.

### Piece 6 — `CalibrationRunner` (Auto-Sync Engine)
- **Goal:** One-click measurement pipeline connecting `NirSync.Audio` and `NirSync.Sync`.
- **Files:** `src/NirSync.Audio/CalibrationRunner.cs`.
- **Key details:**
  - **HFP / Bluetooth Mic Guard:** Warn or reject if the selected recording mic belongs to a Bluetooth headset (opening it forces mono 16 kHz call mode and breaks A2DP stereo playback!). Prefer the built-in laptop mic.
  - Measure ambient noise floor first (500 ms). Warn if room is too loud.
  - Step A: Play 3–5 chirps on Earpiece A while recording; compute median arrival time + SNR.
  - Step B: Play 3–5 chirps on Earpiece B while recording; compute median arrival time + SNR.
  - Compute exact `DelayAMs` / `DelayBMs` (faster device gets delayed; slower gets `0 ms`).
  - Provide clean progress callbacks (`State`, `Message`, `NoiseDb`, `Progress`, `Result`).
- **Done when:** One call runs end-to-end with cancellation support and returns a validated `SyncResult`.

### Piece 7 — `NirSync.App` (Modern Fluent UI)
- **Goal:** Clean, intuitive, interview-worthy Windows 11 desktop UI.
- **Screens & Features:**
  - **Main Dashboard (`MainWindow`):**
    - Start / Stop Sync Engine toggle + status pill
    - Input Capture selector (with quick tip if virtual cable isn't installed yet)
    - Side-by-side **Earpiece A** & **Earpiece B** cards: device dropdown, volume slider, mute toggle, live L/R level bar, delay badge (`+142 ms`)
    - **Master Delay Slider** (`-500 ms` to `+500 ms`) + `-10 / -1 / +1 / +10 ms` fine-tune nudge buttons
    - Saved **Pair Profiles** bar (Load / Save / Delete)
    - Total added latency indicator (for movie lip-sync awareness)
  - **3-Step Guided Auto-Sync Wizard (`SyncWizardDialog`):**
    - Live ambient noise floor meter
    - Animated prompt: *"Hold Earpiece A near laptop mic"* → *"Hold Earpiece B near laptop mic"* → *"Synced! Apply +142 ms"*
    - Explicit laptop-mic picker + Bluetooth-mic warning banner
  - **Diagnostics Page:** Hardware compatibility readout, sample rate match/mismatch check, drift log, and **Copy Diagnostic Report** button.
  - **System Tray:** Minimize to tray, quick Pause/Resume, Mute A/B, Open, Exit.
- **Done when:** `dotnet build src/NirSync.App` succeeds, app launches cleanly in dark Fluent theme, and connects cleanly to `DualAudioEngine` + `CalibrationRunner` + `JsonProfileStore`.

### Piece 8 — CI, Docs & Windows Installer
- **Goal:** Ship-ready GitHub repo and downloadable `.exe`.
- **Files:** `.github/workflows/build.yml`, `README.md`, `installer/NirSync.iss` (Inno Setup) + GitHub Issue template for hardware reports.
- **Done when:** Workflow YAML is valid, README explains setup + VB-Cable + architecture + measured results template, and installer script builds `NirSync-Setup.exe`.

---

## 5. Known Technical Gotchas (Do Not Forget!)

1. **APK vs EXE:** NirSync v1 is **Windows-only (`.exe`)**. Android (`.apk`) is explicitly out of scope for v1.
2. **Bluetooth Dual-A2DP Limit:** Many Windows Bluetooth adapters cannot stream A2DP stereo to two classic Bluetooth earpieces simultaneously. Always test early with `NirSync.Probe` (Piece 3). Supporting Bluetooth+Wired and USB+USB makes NirSync useful everywhere.
3. **Hands-Free Profile (HFP) Trap:** Recording from a Bluetooth earpiece mic switches it from stereo A2DP to muffled 16 kHz mono HFP. Always use the **laptop's built-in mic** for auto-sync.
4. **Loopback Mute Trap:** Muting the physical speaker endpoint in Windows also mutes WASAPI loopback. For true silent routing to both earpieces, route Windows default audio into a silent virtual endpoint (e.g., VB-Cable).
5. **Clock Drift:** Two Bluetooth earpieces have separate crystal clocks (typically 5–50 ppm mismatch). Even after perfect sync, they drift over 15–45 minutes. `DriftTracker` logs this so users know when to re-sync (and enables v2 dynamic resampling).
6. **Zero-Alloc Hot Path:** Never allocate lists/arrays inside audio callback/read loops, or audio will crackle.

---

## 6. Copy-Paste Resume Prompt (For Token Limits / Other Accounts)

Paste this exact message into a new chat to continue seamlessly:

```text
Open workspace C:\Users\nirle\.gemini\antigravity\scratch\NirSync.
Read MASTER_PLAN.md and check the Progress Tracker checkboxes.
Pick up immediately at the first unchecked piece, implement it cleanly with zero placeholders, run the done-when command (build/test), update the checkbox in MASTER_PLAN.md, and summarize what changed.
```
