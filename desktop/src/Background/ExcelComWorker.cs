using I18n = Duet.I18n;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BackgroundAutomation;

internal sealed partial class ExcelComWorker : IDisposable
{
    public const string ProgId = "Excel.Application";
    const int MaximumCells = 4096;
    const int Xlsx = 51;
    static readonly Regex Cell = new(@"\A\$?([A-Za-z]{1,3})\$?([1-9][0-9]{0,6})\z", RegexOptions.CultureInvariant);
    object? application, workbook;
    string? sourcePath, scratchWorkbook;

    public static void Run()
    {
        using var calls=new OfficeCalls();
        using var worker = new ExcelComWorker();
        using var input = new StreamReader(Console.OpenStandardInput(), Duet.Wire.Utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), Duet.Wire.Utf8) { AutoFlush = true };
        try
        {
            while (input.ReadLine() is { } line)
            {
                try
                {
                    using var json = JsonDocument.Parse(line);
                    var request = json.RootElement;
                    string action = StringArgument(request, "action");
                    if (action == "close")
                    {
                        worker.Dispose();
                        output.WriteLine("{\"closed\":true}");
                        return;
                    }
                    output.WriteLine(JsonSerializer.Serialize(worker.Execute(action, request.GetProperty("args"))));
                }
                catch (Exception e) { output.WriteLine(JsonSerializer.Serialize(new { error = OfficeCalls.Message(e) })); }
            }
        }
        catch (IOException) { }
    }

    object Execute(string action, JsonElement args)
    {
        if (action == "initialize") return Initialize();
        if (application == null) throw new InvalidOperationException("Excel has not been initialized.");
        if (action == "open") return Open(args);
        if (workbook == null) throw new InvalidOperationException("No workbook is open.");
        return action switch
        {
            "read" => Read(args),
            "write" => Write(args),
            "calculate" => Calculate(),
            "save_copy" => SaveCopy(args),
            "scene" => Snapshot(),
            "display" => DisplayOffice(args),
            "sample" => SeedWorkbook(),
            "apply" => Edit(args),
            _ => throw new ArgumentException("Unknown Excel action."),
        };
    }

    object Initialize()
    {
        if (application != null) throw new InvalidOperationException("Excel is already initialized.");
        var type = Type.GetTypeFromProgID(ProgId) ?? throw new InvalidOperationException("Desktop Excel is not registered on this computer.");
        var previous = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("EXCEL"))
        {
            using (process) previous.Add(process.Id);
        }
        object candidate = Activator.CreateInstance(type) ?? throw new InvalidOperationException("Excel could not start.");
        dynamic app = candidate;
        try
        {
            int hwnd = app.Hwnd;
            Native.GetWindowThreadProcessId(new IntPtr(hwnd), out uint pid);
            if (pid == 0 || previous.Contains((int)pid))
                throw new InvalidOperationException("Excel returned an existing instance. Its settings and workbooks were left alone.");
            application = candidate;
            app.Visible = false;
            app.DisplayAlerts = false;
            app.EnableEvents = false;
            app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable
            string version = app.Version;
            return new { excelPid = pid, version };
        }
        catch
        {
            if (application == null) Release(candidate);
            else Dispose();
            throw;
        }
    }

    object Open(JsonElement args)
    {
        if (workbook != null) throw new InvalidOperationException("A workbook is already open.");
        string? path = args.TryGetProperty("path", out _) ? WorkbookPath(StringArgument(args, "path")) : null;
        if (path != null) VerifyWorkbookPackage(path);
        dynamic app = application!;
        object books = app.Workbooks;
        try
        {
            dynamic collection = books;
            workbook = path == null
                ? collection.Add(-4167) // xlWBATWorksheet, one sheet with no user template.
                : collection.Open(path, UpdateLinks: 0, ReadOnly: true, Password: "", WriteResPassword: "",
                    IgnoreReadOnlyRecommended: true, Notify: false, AddToMru: false);
            sourcePath = path;
            dynamic book = workbook;
            if (path == null)
            {
                scratchWorkbook = Path.Combine(Path.GetTempPath(), "computer-use-" + Guid.NewGuid().ToString("N") + ".xlsx");
                book.SaveAs(scratchWorkbook, FileFormat: Xlsx, AddToMru: false);
            }
            if (path != null && (int)book.FileFormat is not (Xlsx or 61)) // xlOpenXMLStrictWorkbook
                throw new InvalidOperationException("The source is not an Excel .xlsx workbook.");
            bool readOnly = book.ReadOnly;
            if (path != null && !readOnly)
                throw new InvalidOperationException("Excel did not open the source workbook read-only.");
            object sheets = book.Worksheets;
            try
            {
                dynamic worksheets = sheets;
                var names = new List<string>();
                int count = worksheets.Count;
                for (int i = 1; i <= count; i++)
                {
                    object sheet = worksheets.Item[i];
                    try { if ((int)((dynamic)sheet).Visible == -1) names.Add((string)((dynamic)sheet).Name); }
                    finally { Release(sheet); }
                }
                if (names.Count == 0) throw new InvalidOperationException(I18n.T("Core.NoSheet"));
                this.sheets = names.ToArray();
                return new { sourcePath, sheets = names, openedReadOnly = readOnly, applicationVisible = (bool)app.Visible };
            }
            finally { Release(sheets); }
        }
        finally { Release(books); }
    }

    object Read(JsonElement args)
    {
        string sheet = StringArgument(args, "sheet");
        var bounds = ParseRange(StringArgument(args, "range"));
        bool formulas = args.TryGetProperty("include_formulas", out var flag) && flag.GetBoolean();
        return WithRange(sheet, bounds, cellRange =>
        {
            dynamic range = cellRange;
            object? values = range.Value2;
            object? formulaValues = formulas ? range.Formula : null;
            return new { sheet, range = bounds.Address, values = Grid(values, bounds),
                formulas = formulas ? Grid(formulaValues, bounds) : null };
        });
    }

    object Write(JsonElement args)
    {
        string sheet = StringArgument(args, "sheet");
        string start = StringArgument(args, "start");
        var first = ParseCell(start);
        bool asFormulas = args.TryGetProperty("formulas", out var flag) && flag.GetBoolean();
        var entries = args.GetProperty("values");
        if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() == 0 ||
            entries[0].ValueKind != JsonValueKind.Array || entries[0].GetArrayLength() == 0)
            throw new ArgumentException("Supply a nonempty rectangular array of rows.");
        int rows = entries.GetArrayLength(), columns = entries[0].GetArrayLength();
        var bounds = new Bounds(first.Row, first.Column, first.Row + rows - 1, first.Column + columns - 1);
        bounds.Validate();
        var values = Array.CreateInstance(typeof(object), [rows, columns], [1, 1]);
        for (int row = 0; row < rows; row++)
        {
            if (entries[row].ValueKind != JsonValueKind.Array || entries[row].GetArrayLength() != columns)
                throw new ArgumentException("Every row must have the same number of columns.");
            for (int column = 0; column < columns; column++)
                values.SetValue(CellValue(entries[row][column], asFormulas), row + 1, column + 1);
        }
        return WithRange(sheet, bounds, cellRange =>
        {
            dynamic range = cellRange;
            object? payload = rows == 1 && columns == 1 ? values.GetValue(1, 1) : values;
            if (asFormulas) range.Formula = payload;
            else range.Value2 = payload;
            return new { sheet, range = bounds.Address, cellsWritten = rows * columns };
        });
    }

    object Calculate()
    {
        ((dynamic)application!).Calculate();
        return new { calculated = true };
    }

    object SaveCopy(JsonElement args)
    {
        string destination = WorkbookPath(StringArgument(args, "path"));
        string folder = Path.GetDirectoryName(destination)!;
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The output folder does not exist.");
        if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("The output path already exists. Choose a new .xlsx path.");
        string temporary = Path.Combine(folder, ".computer-use-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            ((dynamic)workbook!).SaveCopyAs(temporary);
            File.Move(temporary, destination, overwrite: false);
            return new { path = destination, saved = true, sourcePath };
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    T WithRange<T>(string sheetName, Bounds bounds, Func<object, T> call)
    {
        object worksheets = ((dynamic)workbook!).Worksheets;
        try
        {
            object sheet = ((dynamic)worksheets).Item[sheetName];
            try
            {
                object range = ((dynamic)sheet).Range[bounds.Address];
                try { return call(range); }
                finally { Release(range); }
            }
            finally { Release(sheet); }
        }
        finally { Release(worksheets); }
    }

    static object? CellValue(JsonElement value, bool asFormula)
    {
        if (asFormula)
        {
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 1 and <= 8192 } text ||
                !text.StartsWith('=') || text.Contains('\0'))
                throw new ArgumentException("Formula mode requires an Excel formula beginning with = in each cell.");
            return text;
        }
        return value.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when value.TryGetDouble(out double number) && double.IsFinite(number) => number,
            JsonValueKind.String when value.GetString() is { Length: <= 32766 } literal && !literal.Contains('\0') => "'" + literal,
            _ => throw new ArgumentException("Values must be finite numbers, booleans, strings, or null."),
        };
    }

    static object?[][] Grid(object? raw, Bounds bounds)
    {
        var grid = new object?[bounds.Rows][];
        if (raw is Array array && array.Rank == 2)
        {
            int firstRow = array.GetLowerBound(0), firstColumn = array.GetLowerBound(1);
            for (int row = 0; row < bounds.Rows; row++)
            {
                grid[row] = new object?[bounds.Columns];
                for (int column = 0; column < bounds.Columns; column++)
                    grid[row][column] = JsonCell(array.GetValue(firstRow + row, firstColumn + column));
            }
        }
        else
        {
            if (bounds.Rows != 1 || bounds.Columns != 1) throw new InvalidDataException("Excel returned an unexpected range shape.");
            grid[0] = [JsonCell(raw)];
        }
        return grid;
    }

    internal static object? JsonCell(object? value) => value switch
    {
        // Excel marshals numeric cells as doubles. A VT_ERROR may instead arrive as a boxed SCODE.
        int code when ((uint)code & 0xffff0000u) == 0x800a0000u => CellError(code & 0xffff),
        ErrorWrapper error => CellError(error.ErrorCode & 0xffff),
        null or double or int or bool or string => value,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    static object CellError(int code) => new
    {
        excelError = code,
        display = code switch
        {
            2000 => "#NULL!",
            2007 => "#DIV/0!",
            2015 => "#VALUE!",
            2023 => "#REF!",
            2029 => "#NAME?",
            2036 => "#NUM!",
            2042 => "#N/A",
            2045 => "#SPILL!",
            _ => null,
        },
    };

    static string WorkbookPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            !string.Equals(Path.GetExtension(path), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Supply an absolute local .xlsx file path.");
        return Path.GetFullPath(path);
    }

    static void VerifyWorkbookPackage(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("The source workbook was not found.", path);
        OfficeComWorker.VerifyPackage(path, "xl/workbook.xml",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
    }

    static (int Row, int Column) ParseCell(string address)
    {
        var match = Cell.Match(address);
        if (!match.Success) throw new ArgumentException("Use a single-sheet A1 cell address.");
        int column = 0;
        foreach (char letter in match.Groups[1].Value.ToUpperInvariant()) column = column * 26 + letter - 'A' + 1;
        int row = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        if (row > 1048576 || column > 16384) throw new ArgumentException("The cell is outside Excel's worksheet bounds.");
        return (row, column);
    }

    static Bounds ParseRange(string address)
    {
        string[] parts = address.Split(':');
        if (parts.Length is < 1 or > 2) throw new ArgumentException("Use one rectangular A1 range.");
        var first = ParseCell(parts[0]);
        var last = parts.Length == 1 ? first : ParseCell(parts[1]);
        var bounds = new Bounds(first.Row, first.Column, last.Row, last.Column);
        bounds.Validate();
        return bounds;
    }

    readonly record struct Bounds(int Top, int Left, int Bottom, int Right)
    {
        public int Rows => Bottom - Top + 1;
        public int Columns => Right - Left + 1;
        public string Address => Coordinate(Top, Left) + ":" + Coordinate(Bottom, Right);

        public void Validate()
        {
            if (Rows < 1 || Columns < 1 || Bottom > 1048576 || Right > 16384 || (long)Rows * Columns > MaximumCells)
                throw new ArgumentException($"Use an ordered worksheet range of at most {MaximumCells} cells.");
        }

        static string Coordinate(int row, int column)
        {
            string name = "";
            for (int i = column; i > 0; i = (i - 1) / 26) name = (char)('A' + (i - 1) % 26) + name;
            return name + row.ToString(CultureInfo.InvariantCulture);
        }
    }

    static string StringArgument(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()! : throw new ArgumentException($"Expected string argument {name}.");

    static void Release(object value) => Marshal.ReleaseComObject(value);

    public void Dispose()
    {
        if (workbook is { } book)
        {
            workbook = null;
            try { if (!handedToUser) ((dynamic)book).Close(false); }
            catch (COMException) { }
            finally { Release(book); }
        }
        if (application is { } app)
        {
            application = null;
            try
            {
                object books=((dynamic)app).Workbooks;
                try { if ((int)((dynamic)books).Count==0) ((dynamic)app).Quit(); }
                finally { Release(books); }
            }
            catch (COMException) { }
            finally { Release(app); }
        }
        if (!handedToUser && scratchWorkbook is { } scratch)
        {
            scratchWorkbook = null;
            try { File.Delete(scratch); }
            catch (IOException) { /* A busy instance may still own this exact temporary file. */ }
        }
    }
}
