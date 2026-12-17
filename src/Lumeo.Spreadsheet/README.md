# Lumeo.Spreadsheet

`Spreadsheet` — a first-party Blazor spreadsheet for [Lumeo](https://www.nuget.org/packages/Lumeo):
formulas, several sheets, cell formatting, frozen panes, tables with filters, zoom, and Excel
(`.xlsx`) and CSV export written in .NET with no other package.

Install alongside the Lumeo core package — it registers no services of its own.

## Install

```bash
dotnet add package Lumeo
dotnet add package Lumeo.Spreadsheet
```

```csharp
// Program.cs
builder.Services.AddLumeo();   // the only DI call — core and every satellite share it
```

Full docs: https://lumeo.nativ.sh/components/spreadsheet
