# PhotoBooth

A self-service photo booth kiosk for Windows, built as a portfolio project to practise .NET desktop
development, peripheral integration (webcam, printer) and clean, testable architecture.

> **Status: work in progress (milestone 5 of 6).** This is a learning/portfolio project. It has not been
> deployed or tested in a real-world setting.

The full README (architecture diagram, how to run with a webcam or fake devices, how to print-test with
*Microsoft Print to PDF*, limitations) is written in milestone 6. See [CLAUDE.md](CLAUDE.md) for the
architecture decisions and the milestone checklist.

## Quick start

```powershell
dotnet build PhotoBooth.sln
dotnet test PhotoBooth.sln
dotnet run --project src/PhotoBooth.App                       # webcam (index 0)
dotnet run --project src/PhotoBooth.App -- --camera-index 2   # a different camera
dotnet run --project src/PhotoBooth.App -- --fake             # no webcam or printer needed
dotnet run --project src/PhotoBooth.App -- --fake --pdf-dir .\prints   # fake camera, real print to PDF files
dotnet run --project src/PhotoBooth.App -- --printer "My Printer"      # a specific installed printer
```

Requires the .NET 8 runtime (Desktop) on Windows. The app takes a session's photos with a live preview and
countdown, lets the guest retake, pick a template and a filter, shows the rendered 2 x 6 in strip (600 x 1800 px,
300 DPI) and prints it through the Windows printing system. Without a physical printer use *Microsoft Print to
PDF* (`--pdf-dir`): jobs are saved as PDF files without any dialog.

Payment is manual: on first start the operator sets a 4-8 digit PIN; during a session the attendant takes the cash
and types the PIN on the on-screen pad. Five wrong PINs lock the pad for 30 seconds. There is no payment gateway.

The **Admin** button on the start screen opens a PIN-protected dashboard: sessions and revenue per day and month,
the recent sessions (paid ones that failed to print are marked for a manual reprint), template management (enable,
default, edit the text lines) and booth settings (price, photos per session, timers). Everything is stored in a local
SQLite database under `%LocalAppData%\PhotoBooth`.

## Templates and filters

Templates are folders under [`templates/`](templates): a `template.json` plus optional `overlay.png` and
`logo.png`. Four samples ship with the app, all with artwork drawn in code (original, no third-party assets).
Four filters are available: none, black & white, sepia and vintage. The filters only touch the photos, never
the frame or the text.

![The four sample templates](docs/samples/templates.png)

![The four filters on the Classic template](docs/samples/filters.png)

The pictures above use drawn stand-in "photos"; regenerate them with
`dotnet run --project tools/SampleStripRenderer -- templates docs/samples`.
