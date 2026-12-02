# PhotoBooth

A self-service photo booth kiosk for Windows, built as a portfolio project to practise .NET desktop
development, peripheral integration (webcam, printer) and clean, testable architecture.

> **Status: work in progress (milestone 3 of 6).** This is a learning/portfolio project. It has not been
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
dotnet run --project src/PhotoBooth.App -- --fake             # no hardware needed
```

Requires the .NET 8 runtime (Desktop) on Windows. At this milestone the app can take a session's photos with
a live preview and countdown, retake any of them, let the guest pick a template and a filter, and show the
rendered 2 x 6 in strip (600 x 1800 px, 300 DPI PNG) before "printing". Printing itself and the payment step
are still simulated (printing arrives in milestone 4).

## Templates and filters

Templates are folders under [`templates/`](templates): a `template.json` plus optional `overlay.png` and
`logo.png`. Four samples ship with the app, all with artwork drawn in code (original, no third-party assets).
Four filters are available: none, black & white, sepia and vintage. The filters only touch the photos, never
the frame or the text.

![The four sample templates](docs/samples/templates.png)

![The four filters on the Classic template](docs/samples/filters.png)

The pictures above use drawn stand-in "photos"; regenerate them with
`dotnet run --project tools/SampleStripRenderer -- templates docs/samples`.
