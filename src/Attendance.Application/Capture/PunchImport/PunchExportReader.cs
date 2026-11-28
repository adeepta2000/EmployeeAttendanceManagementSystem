using System.Text;
using System.Text.Json;
using Attendance.Application.Common.Files;
using Attendance.Shared.Results;

namespace Attendance.Application.Capture.PunchImport;

internal enum PunchExportFormat
{
    Csv,
    Json,
}

internal static class PunchExportFormats
{
    /// <summary>The format the file's extension names, or null for any other extension.</summary>
    public static PunchExportFormat? FromFileName(string? fileName) =>
        Path.GetExtension(fileName)?.ToLowerInvariant() switch
        {
            PunchImportLimits.CsvExtension => PunchExportFormat.Csv,
            PunchImportLimits.JsonExtension => PunchExportFormat.Json,
            _ => null,
        };
}

/// <summary>One data row of a device export, as text exactly as written (trimmed); blank values are null.</summary>
internal sealed record PunchExportRow(
    int RowNumber,
    string? EmployeeCode,
    string? PunchTime,
    string? PunchType,
    string? DeviceId,
    string? ExternalRef);

/// <param name="TotalRows">Every data row, the malformed ones included.</param>
/// <param name="RowErrors">Rows that couldn't be read at all, e.g. a CSV line with the wrong number of fields.</param>
internal sealed record PunchExport(int TotalRows, IReadOnlyList<PunchExportRow> Rows, IReadOnlyList<PunchImportError> RowErrors);

/// <summary>
/// Reads a device export (FR-3.3): a CSV file with a header row, or a JSON array of objects. The content is
/// checked whatever the extension and content type claim (spec §2.6): it must be UTF-8 text, with no NUL
/// bytes, no larger than <see cref="PunchImportLimits.MaxFileBytes"/>, and parse as the format the
/// extension names. Pure: no database, no clock.
/// </summary>
internal static class PunchExportReader
{
    public static class Columns
    {
        public const string EmployeeCode = "EmployeeCode";
        public const string PunchTime = "PunchTime";
        public const string PunchType = "PunchType";
        public const string DeviceId = "DeviceId";
        public const string ExternalRef = "ExternalRef";

        public static readonly IReadOnlyList<string> Required = [EmployeeCode, PunchTime, ExternalRef];

        public static readonly IReadOnlyList<string> All = [EmployeeCode, PunchTime, PunchType, DeviceId, ExternalRef];
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static async Task<Result<PunchExport>> ReadAsync(UploadedFile file, CancellationToken cancellationToken)
    {
        var format = PunchExportFormats.FromFileName(file.FileName)
            ?? throw new ArgumentException("The validator lets only .csv and .json files through.", nameof(file));

        // The declared length is the client's word; read no more than the cap allows, plus one byte to notice a larger file.
        var buffer = new byte[PunchImportLimits.MaxFileBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await file.Content.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
        {
            length += read;
        }

        if (length > PunchImportLimits.MaxFileBytes)
        {
            return PunchImportErrors.InvalidFile($"The file is larger than {PunchImportLimits.MaxFileBytes / (1024 * 1024)} MB.");
        }

        var bytes = buffer.AsSpan(0, length);
        if (bytes.IndexOf((byte)0) >= 0)
        {
            return PunchImportErrors.InvalidFile("The file isn't a text file.");
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return PunchImportErrors.InvalidFile("The file isn't UTF-8 text. Save the export as UTF-8 and try again.");
        }

        text = text.TrimStart('﻿');
        if (string.IsNullOrWhiteSpace(text))
        {
            return PunchImportErrors.InvalidFile("The file is empty.");
        }

        var export = format == PunchExportFormat.Csv ? ReadCsv(text) : ReadJson(text);
        if (export.IsSuccess && export.Value.TotalRows > PunchImportLimits.MaxRows)
        {
            return PunchImportErrors.InvalidFile($"The file has {export.Value.TotalRows:N0} rows; import at most {PunchImportLimits.MaxRows:N0} at a time.");
        }

        return export;
    }

    // ---- CSV (RFC 4180: quoted fields may hold commas, quotes as "" and line breaks) ----

    private static Result<PunchExport> ReadCsv(string text)
    {
        var records = ParseCsv(text);
        if (!records.IsSuccess)
        {
            return records.Error;
        }

        var lines = records.Value.Where(r => !(r.Fields.Count == 1 && string.IsNullOrWhiteSpace(r.Fields[0]))).ToList();
        if (lines.Count == 0)
        {
            return PunchImportErrors.InvalidFile("The file is empty.");
        }

        var header = lines[0];
        var columnIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < header.Fields.Count; i++)
        {
            if (MatchColumn(header.Fields[i]) is not { } column)
            {
                continue;
            }

            if (!columnIndex.TryAdd(column, i))
            {
                return PunchImportErrors.InvalidFile($"The header names the {column} column twice.");
            }
        }

        var missing = Columns.Required.Where(c => !columnIndex.ContainsKey(c)).ToList();
        if (missing.Count > 0)
        {
            return PunchImportErrors.InvalidFile(
                $"The first row must be a header naming the columns {string.Join(", ", Columns.Required)}. Missing: {string.Join(", ", missing)}.");
        }

        var rows = new List<PunchExportRow>(lines.Count - 1);
        var errors = new List<PunchImportError>();
        foreach (var line in lines.Skip(1))
        {
            if (line.Fields.Count != header.Fields.Count)
            {
                errors.Add(new PunchImportError(
                    line.LineNumber, null, null, $"The row has {line.Fields.Count} fields; the header has {header.Fields.Count}."));
                continue;
            }

            string? Field(string column) => columnIndex.TryGetValue(column, out var i) ? Clean(line.Fields[i]) : null;
            rows.Add(new PunchExportRow(
                line.LineNumber,
                Field(Columns.EmployeeCode),
                Field(Columns.PunchTime),
                Field(Columns.PunchType),
                Field(Columns.DeviceId),
                Field(Columns.ExternalRef)));
        }

        return new PunchExport(lines.Count - 1, rows, errors);
    }

    private sealed record CsvRecord(int LineNumber, IReadOnlyList<string> Fields);

    private static Result<IReadOnlyList<CsvRecord>> ParseCsv(string text)
    {
        var records = new List<CsvRecord>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var line = 1;
        var recordLine = 1;
        var inQuotes = false;
        var quotedField = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }

                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"' when field.Length == 0 && !quotedField:
                    inQuotes = true;
                    quotedField = true;
                    break;

                case '"':
                    return PunchImportErrors.InvalidFile($"Line {line} has a quote inside an unquoted field. Quote the whole field and double the quote.");

                case ',':
                    fields.Add(field.ToString());
                    field.Clear();
                    quotedField = false;
                    break;

                case '\r' when i + 1 < text.Length && text[i + 1] == '\n':
                    break;

                case '\r' or '\n':
                    fields.Add(field.ToString());
                    records.Add(new CsvRecord(recordLine, [.. fields]));
                    fields.Clear();
                    field.Clear();
                    quotedField = false;
                    line++;
                    recordLine = line;
                    break;

                default:
                    if (quotedField)
                    {
                        // Text after a closing quote, as in "abc"def: only spaces are tolerated.
                        if (!char.IsWhiteSpace(c))
                        {
                            return PunchImportErrors.InvalidFile($"Line {line} has text after a closing quote.");
                        }

                        break;
                    }

                    field.Append(c);
                    break;
            }
        }

        if (inQuotes)
        {
            return PunchImportErrors.InvalidFile($"A quoted field that starts on line {recordLine} is never closed.");
        }

        if (field.Length > 0 || fields.Count > 0 || quotedField)
        {
            fields.Add(field.ToString());
            records.Add(new CsvRecord(recordLine, [.. fields]));
        }

        return Result<IReadOnlyList<CsvRecord>>.Success(records);
    }

    // ---- JSON ----

    private static Result<PunchExport> ReadJson(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 8, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            return PunchImportErrors.InvalidFile("The file isn't valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                var punches = root.EnumerateObject().FirstOrDefault(p => string.Equals(p.Name, "punches", StringComparison.OrdinalIgnoreCase));
                root = punches.Value;
            }

            if (root.ValueKind != JsonValueKind.Array)
            {
                return PunchImportErrors.InvalidFile("The JSON must be an array of punches, or an object with a \"punches\" array.");
            }

            var rows = new List<PunchExportRow>();
            var errors = new List<PunchImportError>();
            var rowNumber = 0;
            foreach (var element in root.EnumerateArray())
            {
                rowNumber++;
                if (element.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(new PunchImportError(rowNumber, null, null, "Each punch must be a JSON object."));
                    continue;
                }

                var values = new Dictionary<string, string?>(StringComparer.Ordinal);
                var rowErrors = new List<PunchImportError>();
                foreach (var property in element.EnumerateObject())
                {
                    if (MatchColumn(property.Name) is not { } column || values.ContainsKey(column))
                    {
                        continue;
                    }

                    switch (property.Value.ValueKind)
                    {
                        case JsonValueKind.String:
                            values[column] = Clean(property.Value.GetString());
                            break;
                        case JsonValueKind.Number:
                            // Device record IDs are often numbers; keep them exactly as written.
                            values[column] = property.Value.GetRawText();
                            break;
                        case JsonValueKind.Null:
                            values[column] = null;
                            break;
                        default:
                            rowErrors.Add(new PunchImportError(rowNumber, null, column, $"{column} must be a string or a number."));
                            break;
                    }
                }

                if (rowErrors.Count > 0)
                {
                    errors.AddRange(rowErrors.Select(e => e with { EmployeeCode = values.GetValueOrDefault(Columns.EmployeeCode) }));
                    continue;
                }

                rows.Add(new PunchExportRow(
                    rowNumber,
                    values.GetValueOrDefault(Columns.EmployeeCode),
                    values.GetValueOrDefault(Columns.PunchTime),
                    values.GetValueOrDefault(Columns.PunchType),
                    values.GetValueOrDefault(Columns.DeviceId),
                    values.GetValueOrDefault(Columns.ExternalRef)));
            }

            return new PunchExport(rowNumber, rows, errors);
        }
    }

    // ---- shared ----

    /// <summary>The column a header or property name stands for, ignoring case, spaces, <c>_</c> and <c>-</c>.</summary>
    private static string? MatchColumn(string? name)
    {
        if (name is null)
        {
            return null;
        }

        var key = new string([.. name.Where(ch => !char.IsWhiteSpace(ch) && ch is not '_' and not '-')]);
        return Columns.All.FirstOrDefault(c => string.Equals(c, key, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
