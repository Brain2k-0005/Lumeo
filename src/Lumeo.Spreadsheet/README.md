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

## Usage

```razor
@using Lumeo

<Spreadsheet Sheets="_sheets" Height="24rem" />

@code {
    private List<Worksheet> _sheets = new()
    {
        new Worksheet
        {
            Name = "Budget",
            Cells =
            {
                ["A1"] = new SheetCell { Value = "Item", Bold = true },
                ["B1"] = new SheetCell { Value = "Cost", Bold = true },
                ["A2"] = new SheetCell { Value = "Hosting" },
                ["B2"] = new SheetCell { Value = "120" },
                ["A3"] = new SheetCell { Value = "Domain" },
                ["B3"] = new SheetCell { Value = "12" },
                ["A4"] = new SheetCell { Value = "Total", Bold = true },
                ["B4"] = new SheetCell { Value = "=SUM(B2:B3)", Bold = true },
            },
        },
    };
}
```

A cell's `Value` is the raw input: a number in invariant culture, text, or a formula starting with `=`.
The toolbar has an Export menu for `.xlsx` and CSV in the browser.

## Server-side export

`SpreadsheetExport` turns the same `Worksheet` list into a file on the server, with no component on the page:

```csharp
ExportFile file = SpreadsheetExport.Export(sheets, SpreadsheetExportFormat.Excel, "budget");
// file.FileName ("budget.xlsx"), file.ContentType, file.Content (byte[])

byte[] xlsx = SpreadsheetExport.ToExcel(sheets);   // every sheet, as an .xlsx workbook
byte[] csv  = SpreadsheetExport.ToCsv(sheets[0]);  // one sheet, as CSV
```

The workbook writer is first-party .NET (`System.IO.Compression`); the package pulls in no other library.

Full docs: https://lumeo.nativ.sh/components/spreadsheet
