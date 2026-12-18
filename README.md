# IFCViewerApp

[English](README.md) | [Русский](README.ru.md)

A desktop application for viewing and exploring IFC building information models.

IFCViewerApp is developed using C#, WPF and the xBIM toolkit. The application provides 3D visualization, model structure navigation and inspection of IFC object properties.

## Features

- Open IFC, IFCZIP and IFCXML files.
- Background model loading with progress indication.
- Navigate the IFC model structure.
- Display 3D geometry.
- Rotate, zoom and pan the 3D view.
- Select objects in the 3D view or model tree.
- Highlight and isolate selected objects.
- Inspect basic IFC attributes and property sets.
- Show or hide application panels independently.
- Application logging.

## Screenshots

### Main application window

![Main application window](Screenshots/01-MainWindow.png)

### 3D model visualization

![3D model visualization](Screenshots/02-Model3D.png)

### Model structure and object properties

![Model structure and properties](Screenshots/03-ModelStructure-Properties.png)

## Architecture

The application follows the MVVM architectural pattern and uses dependency injection.

Main project components:

| Directory | Description |
|---|---|
| `Infrastructure/` | Commands, notifications and logging infrastructure |
| `Models/` | Model data and geometry representations |
| `Services/` | IFC loading, geometry processing and property extraction |
| `ViewModels/` | Application state and presentation logic |
| `Views/` | WPF user interface and 3D visualization |

## Technologies

- C#
- .NET 8
- WPF
- MVVM
- Xbim.Essentials
- Xbim.Geometry
- Microsoft.Extensions.DependencyInjection
- Microsoft.Extensions.Logging

## System Requirements

- Windows x64.
- Visual Studio 2022 17.14 with .NET desktop development components.
- .NET SDK 9.0.3xx.
- .NET 8 Desktop Runtime x64 for framework-dependent execution.
- Internet connection for the initial NuGet package restoration.

## Build Instructions

Open `IFCViewerApp.sln` in Visual Studio 2022.

Alternatively, execute the following commands from the repository root:

```powershell
dotnet --version
dotnet restore IFCViewerApp.sln --locked-mode
dotnet build IFCViewerApp.sln -c Release --no-restore
```

To publish the application:

```powershell
dotnet publish IFCViewerApp.csproj -c Release --no-restore --self-contained false -o artifacts/app
```

The published application is located in `artifacts/app`.

Copy the entire publication directory, including the required DLL files and native dependencies.

## Demo IFC Model

The application was tested using the following publicly available IFC model:

**2022020320211122Wellness center Sama.ifc**

Source: [Open IFC Model](https://openifcmodel.cs.auckland.ac.nz/)

The IFC model is not included in this repository. Please obtain it from the original source.

## Development Assistance

OpenAI ChatGPT and GitHub Copilot/Codex AI tools were used during the development of IFCViewerApp for technical analysis, documentation preparation and development of selected components.

## Third-Party Components

The application uses third-party open-source libraries.

See `THIRD_PARTY_NOTICES.md` for dependency versions and licensing information.

## License

The IFCViewerApp source code is distributed under the MIT License.

See the `LICENSE` file for details.