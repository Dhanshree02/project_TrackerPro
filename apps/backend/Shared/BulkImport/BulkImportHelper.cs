using System.Globalization;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using PMS.API.Shared.Exceptions;

namespace PMS.API.Shared.BulkImport;

public sealed record BulkRowError(
    int Row,
    string? RecordLabel,
    string? Field,
    string Message);

public sealed record BulkUploadResult(
    int Created,
    int Failed,
    IReadOnlyList<BulkRowError> Errors,
    string? ErrorReportBase64 = null,
    string? ErrorReportFileName = null);

public sealed class BulkUploadFileRequest
{
    public IFormFile File { get; set; } = null!;
}

public sealed record CascadingDropdown(
    string ParentColumnHeader,
    string ChildColumnHeader,
    string LookupPrefix,
    IReadOnlyList<(string ParentValue, IReadOnlyList<string> ChildValues)> Groups,
    string ErrorTitle,
    string ErrorMessage,
    string InputMessage,
    bool AllowCustomValue = false);

public static class BulkExcelHelper
{
    public const int MaxRows = 500;
    public const long MaxBytes = 5 * 1024 * 1024;

    public static void ValidateExcelFile(IFormFile? file, long maxBytes = MaxBytes)
    {
        if (file is null || file.Length == 0)
            throw new BadRequestException("Please upload an Excel file (.xlsx).");

        var ext = Path.GetExtension(file.FileName);
        if (!string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new BadRequestException("Only Excel (.xlsx) files are allowed.");

        if (file.Length > maxBytes)
            throw new BadRequestException("The Excel file must be 5 MB or smaller.");
    }

    public static byte[] BuildTemplateWorkbook(
        string sheetName,
        IReadOnlyList<string> headers,
        ISet<string> mandatoryHeaders,
        IReadOnlyList<string> exampleRow,
        IReadOnlyList<(string ColumnHeader, string LookupHeader, IReadOnlyList<string> Values)> dropdowns,
        IReadOnlyList<(string Field, string Required, string Rule)> instructions,
        IReadOnlyList<CascadingDropdown>? cascadingDropdowns = null,
        ISet<string>? textColumnHeaders = null,
        Action<IXLWorksheet, IXLWorksheet, int>? configureWorkbook = null)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);
        sheet.SheetView.FreezeRows(1);

        var cascadingChildColumns = new HashSet<string>(
            (cascadingDropdowns ?? []).Select(c => c.ChildColumnHeader),
            StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < headers.Count; i++)
        {
            var col = i + 1;
            var header = headers[i];
            var isMandatory = mandatoryHeaders.Contains(header);
            var cell = sheet.Cell(1, col);
            cell.Value = isMandatory ? $"{header} *" : header;
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = isMandatory ? XLColor.White : XLColor.FromHtml("#0F172A");
            cell.Style.Fill.BackgroundColor = isMandatory
                ? XLColor.FromHtml("#B91C1C")
                : XLColor.FromHtml("#E2E8F0");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.BottomBorderColor = XLColor.FromHtml("#94A3B8");
            sheet.Column(col).Width = Math.Clamp(header.Length + 8, 18, 42);

            if (textColumnHeaders is not null && textColumnHeaders.Contains(header))
            {
                sheet.Range(2, col, MaxRows + 1, col).Style.NumberFormat.Format = "@";
            }
        }
        sheet.Row(1).Height = 26;

        for (var i = 0; i < exampleRow.Count && i < headers.Count; i++)
        {
            var col = i + 1;
            var cell = sheet.Cell(2, col);
            cell.Value = exampleRow[i] ?? string.Empty;
            if (textColumnHeaders is not null && textColumnHeaders.Contains(headers[i]))
            {
                cell.Style.NumberFormat.Format = "@";
            }
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        }

        var lookups = workbook.Worksheets.Add("Lookups");
        lookups.Visibility = XLWorksheetVisibility.VeryHidden;
        var lookupCol = 1;

        int FindHeaderCol(string columnHeader)
        {
            for (var h = 0; h < headers.Count; h++)
            {
                if (string.Equals(headers[h], columnHeader, StringComparison.OrdinalIgnoreCase))
                    return h + 1;
            }
            return -1;
        }

        foreach (var (columnHeader, lookupHeader, rawValues) in dropdowns)
        {
            if (cascadingChildColumns.Contains(columnHeader))
                continue;

            var values = rawValues
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (values.Count == 0) continue;

            lookups.Cell(1, lookupCol).Value = lookupHeader;
            lookups.Cell(1, lookupCol).Style.Font.Bold = true;
            for (var r = 0; r < values.Count; r++)
            {
                lookups.Cell(r + 2, lookupCol).Value = values[r];
            }

            var headerIdx = FindHeaderCol(columnHeader);
            if (headerIdx > 0)
            {
                var colLetter = XLHelper.GetColumnLetterFromNumber(lookupCol);
                var rangeFormula = $"Lookups!${colLetter}$2:${colLetter}${values.Count + 1}";
                var validation = sheet.Range(2, headerIdx, MaxRows + 1, headerIdx).CreateDataValidation();
                validation.List(rangeFormula, true);
                validation.IgnoreBlanks = true;
                validation.InCellDropdown = true;
                validation.ErrorStyle = XLErrorStyle.Warning;
            }

            lookupCol++;
        }

        if (cascadingDropdowns is { Count: > 0 })
        {
            var usedRangeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var helperColIdx = headers.Count + 1;

            foreach (var cascade in cascadingDropdowns)
            {
                var parentCol = FindHeaderCol(cascade.ParentColumnHeader);
                var childCol = FindHeaderCol(cascade.ChildColumnHeader);
                if (parentCol <= 0 || childCol <= 0) continue;

                var rangeByParent = new List<(string ParentValue, string RangeName)>();
                foreach (var group in cascade.Groups)
                {
                    var items = group.ChildValues
                        .Where(v => !string.IsNullOrWhiteSpace(v))
                        .Select(v => v.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (items.Count == 0) continue;

                    var rangeName = SafeDefinedName(cascade.LookupPrefix, group.ParentValue, usedRangeNames);
                    lookups.Cell(1, lookupCol).Value = rangeName;
                    lookups.Cell(1, lookupCol).Style.Font.Bold = true;
                    for (var r = 0; r < items.Count; r++)
                    {
                        lookups.Cell(r + 2, lookupCol).Value = items[r];
                    }

                    workbook.DefinedNames.Add(
                        rangeName,
                        lookups.Range(2, lookupCol, items.Count + 1, lookupCol));
                    rangeByParent.Add((group.ParentValue.Trim(), rangeName));
                    lookupCol++;
                }

                if (rangeByParent.Count == 0) continue;

                var mapKeyCol = lookupCol++;
                var mapRangeCol = lookupCol++;
                lookups.Cell(1, mapKeyCol).Value = $"{cascade.LookupPrefix}Key";
                lookups.Cell(1, mapRangeCol).Value = $"{cascade.LookupPrefix}Range";
                lookups.Cell(1, mapKeyCol).Style.Font.Bold = true;
                lookups.Cell(1, mapRangeCol).Style.Font.Bold = true;

                for (var i = 0; i < rangeByParent.Count; i++)
                {
                    lookups.Cell(i + 2, mapKeyCol).Value = rangeByParent[i].ParentValue;
                    lookups.Cell(i + 2, mapRangeCol).Value = rangeByParent[i].RangeName;
                }

                var parentLetter = XLHelper.GetColumnLetterFromNumber(parentCol);
                var mapKeyLetter = XLHelper.GetColumnLetterFromNumber(mapKeyCol);
                var mapRangeLetter = XLHelper.GetColumnLetterFromNumber(mapRangeCol);
                var mapLastRow = rangeByParent.Count + 1;

                var helperLetter = XLHelper.GetColumnLetterFromNumber(helperColIdx);
                for (var row = 2; row <= MaxRows + 1; row++)
                {
                    sheet.Cell(row, helperColIdx).FormulaA1 =
                        $"IF({parentLetter}{row}=\"\",\"\",IFERROR(VLOOKUP({parentLetter}{row},Lookups!${mapKeyLetter}$2:${mapRangeLetter}${mapLastRow},2,FALSE),\"\"))";
                }
                sheet.Column(helperColIdx).Hide();

                var validation = sheet.Range(2, childCol, MaxRows + 1, childCol).CreateDataValidation();
                validation.List($"=INDIRECT({helperLetter}2)", true);
                validation.IgnoreBlanks = true;
                validation.InCellDropdown = true;
                validation.ErrorStyle = cascade.AllowCustomValue ? XLErrorStyle.Warning : XLErrorStyle.Stop;
                validation.ErrorTitle = cascade.ErrorTitle;
                validation.ErrorMessage = cascade.ErrorMessage;
                validation.ShowErrorMessage = !cascade.AllowCustomValue;
                validation.ShowInputMessage = true;
                validation.InputTitle = cascade.ChildColumnHeader;
                validation.InputMessage = cascade.InputMessage;

                helperColIdx++;
            }
        }

        configureWorkbook?.Invoke(sheet, lookups, lookupCol);

        if (lookupCol == 1 && configureWorkbook is null)
        {
            workbook.Worksheets.Delete("Lookups");
        }

        if (instructions.Count > 0)
        {
            var guide = workbook.Worksheets.Add("Instructions");
            guide.SheetView.FreezeRows(1);
            guide.Cell(1, 1).Value = "Column";
            guide.Cell(1, 2).Value = "Required";
            guide.Cell(1, 3).Value = "Validation & Allowed Format";
            guide.Range(1, 1, 1, 3).Style.Font.Bold = true;
            guide.Range(1, 1, 1, 3).Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");

            for (var i = 0; i < instructions.Count; i++)
            {
                var r = i + 2;
                guide.Cell(r, 1).Value = instructions[i].Field;
                guide.Cell(r, 2).Value = instructions[i].Required;
                guide.Cell(r, 3).Value = instructions[i].Rule;
            }

            guide.Column(1).Width = 34;
            guide.Column(2).Width = 18;
            guide.Column(3).Width = 72;
        }

        workbook.FullCalculationOnLoad = true;

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    private static string SafeDefinedName(string prefix, string rawKey, ISet<string> used)
    {
        var chars = (rawKey ?? string.Empty).Trim()
            .Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')
            .ToArray();
        var body = new string(chars).Trim('_');
        if (string.IsNullOrEmpty(body)) body = "Item";
        var seed = $"{prefix}{body}";
        if (seed.Length > 240) seed = seed[..240];
        var candidate = seed;
        var n = 2;
        while (!used.Add(candidate))
        {
            candidate = $"{seed}_{n}";
            n++;
        }
        return candidate;
    }

    public static string BuildErrorReportBase64(
        IReadOnlyList<BulkRowError> errors,
        IReadOnlyList<string> headers,
        IReadOnlyList<(int RowNumber, Dictionary<string, string> RawCells)> rows)
    {
        using var workbook = new XLWorkbook();

        var summary = workbook.Worksheets.Add("Error Report");
        summary.SheetView.FreezeRows(1);
        summary.Cell(1, 1).Value = "Row #";
        summary.Cell(1, 2).Value = "Record";
        summary.Cell(1, 3).Value = "Field";
        summary.Cell(1, 4).Value = "Error Message";
        summary.Range(1, 1, 1, 4).Style.Font.Bold = true;
        summary.Range(1, 1, 1, 4).Style.Font.FontColor = XLColor.White;
        summary.Range(1, 1, 1, 4).Style.Fill.BackgroundColor = XLColor.FromHtml("#B91C1C");

        for (var i = 0; i < errors.Count; i++)
        {
            var r = i + 2;
            var err = errors[i];
            summary.Cell(r, 1).Value = err.Row;
            summary.Cell(r, 2).Value = err.RecordLabel ?? "";
            summary.Cell(r, 3).Value = err.Field ?? "";
            summary.Cell(r, 4).Value = err.Message;
        }

        summary.Column(1).Width = 10;
        summary.Column(2).Width = 28;
        summary.Column(3).Width = 24;
        summary.Column(4).Width = 64;

        if (rows.Count > 0 && headers.Count > 0)
        {
            var errorsByRow = errors
                .GroupBy(e => e.Row)
                .ToDictionary(g => g.Key, g => string.Join(" | ", g.Select(x => string.IsNullOrWhiteSpace(x.Field) ? x.Message : $"{x.Field}: {x.Message}")));

            var dataSheet = workbook.Worksheets.Add("Uploaded Rows");
            dataSheet.SheetView.FreezeRows(1);
            dataSheet.Cell(1, 1).Value = "Row #";
            dataSheet.Cell(1, 2).Value = "Validation Errors";
            for (var c = 0; c < headers.Count; c++)
            {
                dataSheet.Cell(1, c + 3).Value = headers[c];
            }
            dataSheet.Range(1, 1, 1, headers.Count + 2).Style.Font.Bold = true;
            dataSheet.Range(1, 1, 1, headers.Count + 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");

            for (var i = 0; i < rows.Count; i++)
            {
                var r = i + 2;
                var (rowNum, cells) = rows[i];
                errorsByRow.TryGetValue(rowNum, out var errText);

                dataSheet.Cell(r, 1).Value = rowNum;
                dataSheet.Cell(r, 2).Value = errText ?? "";
                for (var c = 0; c < headers.Count; c++)
                {
                    var key = NormalizeHeader(headers[c]);
                    dataSheet.Cell(r, c + 3).Value = cells.TryGetValue(key, out var val) ? val : "";
                }

                if (!string.IsNullOrWhiteSpace(errText))
                {
                    dataSheet.Range(r, 1, r, headers.Count + 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEF2F2");
                }
            }

            dataSheet.Column(1).Width = 10;
            dataSheet.Column(2).Width = 48;
            for (var c = 0; c < headers.Count; c++)
            {
                dataSheet.Column(c + 3).Width = Math.Clamp(headers[c].Length + 6, 16, 36);
            }
        }

        workbook.FullCalculationOnLoad = true;

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return Convert.ToBase64String(ms.ToArray());
    }

    public static IXLWorksheet OpenFirstWorksheet(Stream stream)
    {
        var workbook = new XLWorkbook(stream);
        return workbook.Worksheets.FirstOrDefault()
            ?? throw new BadRequestException("The Excel workbook does not contain any worksheet.");
    }

    public static Dictionary<string, int> ReadHeaders(IXLWorksheet sheet)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lastCol = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        for (var col = 1; col <= lastCol; col++)
        {
            var key = NormalizeHeader(sheet.Cell(1, col).GetString());
            if (key.Length == 0 || map.ContainsKey(key)) continue;
            map[key] = col;
        }
        return map;
    }

    public static void AddAliases(Dictionary<string, int> map, params (string Alias, string Canonical)[] aliases)
    {
        foreach (var (alias, canonical) in aliases)
        {
            var a = NormalizeHeader(alias);
            var c = NormalizeHeader(canonical);
            if (!map.ContainsKey(c) && map.TryGetValue(a, out var col))
            {
                map[c] = col;
            }
        }
    }

    public static Dictionary<string, string> ReadRowByHeaders(IXLRow row, Dictionary<string, int> headerMap)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, col) in headerMap)
        {
            values[key] = ReadCell(row.Cell(col));
        }
        return values;
    }

    public static bool IsRowEmpty(Dictionary<string, string> values) =>
        values.Values.All(string.IsNullOrWhiteSpace);

    public static string ReadCell(IXLCell cell)
    {
        if (cell.IsEmpty()) return "";
        if (cell.HasFormula)
        {
            var cached = cell.CachedValue;
            if (!cached.IsBlank)
            {
                if (cached.IsDateTime)
                    return cached.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (cached.IsNumber)
                    return FormatNumericOrExcelDate(cell, cached.GetNumber());
                return cached.ToString(CultureInfo.InvariantCulture).Trim();
            }

            try
            {
                var evaluated = cell.Value;
                if (evaluated.IsBlank) return "";
                if (evaluated.IsDateTime)
                    return evaluated.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (evaluated.IsNumber)
                    return FormatNumericOrExcelDate(cell, evaluated.GetNumber());
                return evaluated.ToString(CultureInfo.InvariantCulture).Trim();
            }
            catch
            {
                return "";
            }
        }
        if (cell.DataType == XLDataType.DateTime)
            return cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (cell.DataType == XLDataType.Number)
            return FormatNumericOrExcelDate(cell, cell.GetDouble());
        return cell.GetString().Trim();
    }

    private static string FormatNumericOrExcelDate(IXLCell cell, double numericValue)
    {
        if (cell.Style.DateFormat.Format.Contains('y', StringComparison.OrdinalIgnoreCase) && numericValue > 366)
        {
            try
            {
                var dt = DateTime.FromOADate(numericValue);
                if (dt.Year > 1900)
                    return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            catch
            {
                // Fall back to numeric formatting below
            }
        }
        return numericValue.ToString("0.################", CultureInfo.InvariantCulture);
    }

    public static string NormalizeHeader(string raw)
    {
        var chars = raw.Trim().ToLowerInvariant()
            .Where(char.IsAsciiLetterOrDigit)
            .ToArray();
        return new string(chars);
    }

    public static string Get(Dictionary<string, string> row, string headerOrKey)
    {
        var key = NormalizeHeader(headerOrKey);
        return row.TryGetValue(key, out var val) ? val.Trim() : "";
    }

    public static DateOnly? ParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = raw.Trim();
        string[] formats = ["dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "yyyy/MM/dd"];
        if (DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;
        return null;
    }

    public static int? ParseInt(string? raw) =>
        int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) ? val : null;

    public static decimal? ParseDecimal(string? raw) =>
        decimal.TryParse(raw?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var val) ? val : null;
}

