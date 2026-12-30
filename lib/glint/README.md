# Glint client

Crash, error and usage reporting goes to Glint, the monitor in bizsites (Shiny Software's own, `https://glint.acrhome.ca`).
The client isn't published to NuGet yet, so its libraries are kept here and referenced from `ShinyWonderland.csproj`.

| File | What it is | Built from |
|---|---|---|
| `Shiny.Glint.Client.dll` (+ `.xml`) | the client: a session per run, app and device details, errors, crashes with their breadcrumbs, feedback, usage and spans from `ActivitySource`s | `bizsites/src/Glint/Shiny.Glint.Client` |
| `Shiny.Glint.Client.Maui.dll` (+ `.xml`) | `UseGlint`: MAUI breadcrumbs (Shell navigation, taps, lifecycle) | `bizsites/src/Glint/Shiny.Glint.Client.Maui` |
| `Shiny.Glint.Protocol.dll` (+ `.xml`) | the wire format the client sends | `bizsites/src/Glint/Shiny.Glint.Protocol` |

Built Release for net11.0 from bizsites `bced679d`. `Shiny.Glint.Client.Maui` is built against MAUI 11.0.20, so keep
it in step with `MauiVersion` in `Directory.packages.props`.

To update: build `bizsites/src/Glint/Shiny.Glint.Client.Maui/Shiny.Glint.Client.Maui.csproj -c Release
-p:GenerateDocumentationFile=true` and copy the three `.dll` and `.xml` files from its `bin/Release/net11.0` here.

Once the packages are on NuGet, swap the `Reference`s in the csproj for `PackageReference`s and delete this folder.
