# PhotoBooth — project guide

Portfolio mini project: a self-service photo booth kiosk for Windows (.NET 8, WPF, MVVM). It demonstrates
desktop development, peripheral integration (webcam, printer) and clean, testable architecture.
It is **not** a client project and is **not** production-tested. Never claim real-world deployment.

## Working agreement
- Work milestone by milestone. After each: build, run tests, summarize, **stop for review**.
- Ask before adding any NuGet dependency that is not listed under "Approved packages".
- Small commits with clear messages. Never commit photos, databases, logs, settings files, or secrets.
- No copyrighted or branded assets; placeholder artwork must be original.

## Build / test / run
```powershell
dotnet build PhotoBooth.sln
dotnet test PhotoBooth.sln
dotnet run --project src/PhotoBooth.App                          # real webcam, index 0
dotnet run --project src/PhotoBooth.App -- --camera-index 2      # pick another camera
dotnet run --project src/PhotoBooth.App -- --fake                # no hardware: moving test pattern
```
- Environment: only .NET SDK 10 is installed, projects target `net8.0` (runtimes 8.0.x are installed).
  `dotnet new` templates only offer net10.0, so csproj files are written by hand.
- Logs: `%LocalAppData%\PhotoBooth\logs\photobooth-<date>.log` (Serilog, rolling daily, 14 files).
- Cameras: OpenCV indices are not named. On the dev machine indices 0 and 1 opened but returned near-black
  frames and index 2 returned a normal image, so use `--camera-index 2` there. Printer, payment and strip
  renderer are still fakes (M3/M4).
- Print testing without a printer: use the "Microsoft Print to PDF" printer (M4).
- UI can be driven headlessly with UI Automation (PowerShell `System.Windows.Automation`, `InvokePattern` on
  buttons by name) — used to verify M2 flows without screenshots. Do not screenshot the webcam preview.

## Solution layout
```
PhotoBooth.sln
Directory.Build.props        shared C# settings (nullable, implicit usings)
Directory.Packages.props     central package versions (CPM)
src/PhotoBooth.Core            net8.0           domain, interfaces, state machine, controller. NO UI/hardware deps
src/PhotoBooth.Infrastructure  net8.0-windows   fakes now; webcam, printing, Skia, SQLite later
src/PhotoBooth.App             net8.0-windows   WPF, view models, DI composition root
tests/PhotoBooth.Tests         net8.0-windows   xUnit
```

## Architecture decisions
1. **Core is pure.** Only `Microsoft.Extensions.Logging.Abstractions` is allowed. Enforced by
   `CoreArchitectureTests` (assembly references + csproj contents). Core targets plain `net8.0`.
2. **Rendering lives in Infrastructure.** Core owns the layout engine (template + shots -> slot rectangles),
   `IStripRenderer`, and filter definitions; the SkiaSharp renderer is in Infrastructure. Keeps native
   binaries out of Core.
3. **State machine is a pure transition table** (`SessionStateMachine`). Invalid triggers are rejected, never
   thrown. Every non-Idle state has an exit to Idle (tested by graph search). Failures return to Idle with a
   `SessionOutcome`; there is no stuck "error" state.
4. **`SessionController` orchestrates devices + timers + state machine.** It guarantees return to Idle on any
   failure (camera, printer, renderer, payment, timeout, unhandled exception). One `SessionSummary` is raised per
   session on return to Idle (`SessionEnded`) — M5 persists these.
5. **Time is injected** (`TimeProvider`); tests use `ManualTimeProvider` (no sleeping, deterministic timers).
6. **Money is integer minor units** (`long PriceMinor`) so SQLite/EF aggregation is exact.
7. **Devices throw `CameraException` / `PrinterException`**; controller converts any other exception from a
   device into the same failure path.
8. **Capture/print timeouts** are operation timeouts in the controller (Capturing and Printing have no
   inactivity timer); guest-facing screens (payment, review, choose, preview) use the inactivity timer.
9. **Paid session that fails to print**: retried `PrintRetries` times, then Idle with outcome `PrinterError`
   and `Paid = true` — shown in the admin view for manual handling.
10. **Secrets**: admin PIN is stored as a salted PBKDF2 hash in a user-settings file under `%LocalAppData%`
    (set on first run). No default PIN in source.
11. **Webcam = `WebcamCameraProvider` over an `IVideoSource` seam.** OpenCV (`OpenCvVideoSourceFactory`, DirectShow,
    MJPG, 1280x720) sits behind `IVideoSource`/`IVideoSourceFactory`, so the threading, warm-up and disconnect
    logic is unit-tested with a scripted source. While previewing, one read thread keeps the newest full-res
    frame; preview frames are decimated to <=640 px and throttled to 20 fps; `CaptureStillAsync` returns the
    first frame that arrives after the call (never a stale one). 10 warm-up frames are dropped after opening.
    50 consecutive failed reads = `Faulted` (once), the device is released. Stopping the preview releases the
    camera (light off), so a retake re-opens it (~1.5 s).
12. **Preview is mirrored in the UI only** (`ScaleTransform`); stills are saved un-mirrored.
13. **Preview frames never queue**: the view model drops a frame while the UI is still busy with the last one.
14. **Fakes live in Infrastructure/Fakes** (`FakeCameraProvider`, `FakePrinterService`, `MockPaymentProvider`,
    `FakeStripRenderer`) and are used by both tests and the app's "no hardware" mode.

## Key interfaces (Core)
`ICameraProvider`, `IPrinterService`, `IPaymentProvider`, `IStripRenderer`; `ITemplateRepository` arrives in M3.
A DSLR camera provider must be addable without changing Core.

## Session flow
`Idle -> AwaitingPayment -> Capturing -> Review -> ChooseTemplateAndFilter -> Preview -> Printing -> ThankYou -> Idle`
Exits to Idle: `Cancel`, `InactivityTimeout`, `CameraDisconnected` (Capturing), `PrinterError` (Printing),
`UnhandledError` (any state). Guests cannot cancel while Printing.

## Approved packages
CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Microsoft.Extensions.Logging.Abstractions,
Serilog, Serilog.Sinks.File, Serilog.Extensions.Logging, Microsoft.NET.Test.Sdk, xunit,
xunit.runner.visualstudio.
Added in M2: OpenCvSharp4 + OpenCvSharp4.runtime.win (4.13.0.20261107, Infrastructure only).
Approved for later milestones (not added yet): SkiaSharp,
Microsoft.EntityFrameworkCore.Sqlite (8.x), Microsoft.EntityFrameworkCore.Design (8.x, dev-only).
Deliberately not used: Moq, FluentAssertions, Generic Host, OpenCvSharp WPF extensions.

## Milestones
- [x] **M1** Solution skeleton, DI, CLAUDE.md, state machine + controller + tests with fake devices, minimal WPF harness
- [x] **M2** Webcam preview + capture in WPF, countdown overlay, retake (single shot or all)
- [ ] **M3** Layout engine, JSON templates (3 samples), filters, render 600x1800 PNG, tests
- [ ] **M4** Printing service (2x6 in) + print-to-PDF verification, manual PIN payment flow
- [ ] **M5** SQLite storage + admin dashboard (PIN-protected), settings
- [ ] **M6** Kiosk polish (fullscreen, touch, inactivity), error handling, README, demo GIF instructions

## Test status
M1: 96 tests (state machine transitions + failure paths, controller flows against fakes, Core purity guard).
M2: 124 tests (+ webcam provider with a scripted device, frame scaler, provider + controller together).
Not covered by unit tests: `OpenCvVideoSource` itself and the WPF view (checked by hand / UI Automation).
Real-webcam check done on the dev machine: 4 stills at 1280x720 through the full UI flow. Physically unplugging
the camera mid-session has NOT been tried on real hardware (only simulated).
