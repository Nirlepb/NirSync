# NirSync

**NirSync** is a Windows desktop app that plays one laptop's audio on **two output devices simultaneously** — aligned in sync so two friends can listen together.

> Status: **v0.3.0 — Verified live on real dual Bluetooth earpieces (`realme Buds Q2 Neo` + `OnePlus Nord Buds 2r`)!**

---

## Features

- **Dual WASAPI Engine:** Captures one audio source and streams to two outputs (Bluetooth + Bluetooth, Bluetooth + Wired/USB, or two USB DACs) with independent delay, volume, mute, and L/R balance.
- **Zero-Alloc DSP:** Lock-free ring buffer, crossfade delay line (no clicks while sliding), automatic sample-rate resampling (`44.1` vs `48 kHz`), and `tanh` soft limiter.
- **Log-Chirp Auto-Sync Wizard:** Plays Hann-windowed log-swept chirps (`250 Hz–5.5 kHz`) through each earpiece, correlates them via radix-2 FFT with parabolic sub-sample refinement, rejects outliers using MAD, and guards against the Bluetooth Hands-Free (HFP) mic trap.
- **Saved Pair Profiles:** Remembers delays and volumes for each pair of earpieces locally.
- **Drift Tracking & Diagnostics:** Tracks ppm clock skew across measurements and exports a one-click markdown diagnostic report for GitHub Issues.
- **System Tray Mode:** Keeps running cleanly in the background during movies.

---

## Quick Start

### 1. Run Hardware Probe First
```powershell
dotnet run --project src/NirSync.Probe
```
Pick Device A and Device B to confirm whether your Windows adapter supports simultaneous playback.

### 2. Run Unit Tests
```powershell
dotnet test NirSync.sln
```

### 3. Launch NirSync Desktop App
```powershell
dotnet run --project src/NirSync.App
```

### Silent Routing Tip (Optional)
Windows mutes WASAPI loopback if you mute the physical speakers. To listen *only* in both earpieces with no laptop speaker sound, install the official free **VB-Cable** driver from https://vb-audio.com/Cable/, set Windows default output to **CABLE Input**, and choose **CABLE Input** as the Audio Source in NirSync.

---

## Architecture

| Project | Purpose |
|---|---|
| `src/NirSync.Core` | Shared models, contracts, JSON profile store, diagnostic report builder |
| `src/NirSync.Sync` | Pure DSP math: log-chirp generator, FFT cross-correlation, MAD median math, ppm drift tracker |
| `src/NirSync.Audio` | WASAPI capture/playback, lock-free ring buffer, smooth delay line, soft limiter, auto-sync runner |
| `src/NirSync.Probe` | CLI tool to test dual-output hardware support |
| `src/NirSync.App` | Dark Fluent Windows desktop app (`WPF` + `CommunityToolkit.Mvvm` + system tray) |
| `tests/NirSync.Tests` | xUnit tests covering DSP math, ring buffer safety, delay lines, and profile persistence |

---

## Hardware Compatibility Table

| Laptop / Adapter | Earpiece A | Earpiece B | Dual Output? | Skew Before Sync | Notes |
|---|---|---|---|---|---|
| Intel(R) Wireless Bluetooth(R) (Win 11) | realme Buds Q2 Neo (48kHz 2ch) | OnePlus Nord Buds 2r (48kHz 2ch) | **Yes** | ~1–33 ms | Worked live with YouTube via Speakers loopback |
