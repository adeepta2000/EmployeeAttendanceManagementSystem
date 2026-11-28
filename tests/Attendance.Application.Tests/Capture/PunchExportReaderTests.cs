using System.Text;
using Attendance.Application.Capture;
using Attendance.Application.Capture.PunchImport;
using Attendance.Application.Common.Files;
using FluentAssertions;

namespace Attendance.Application.Tests.Capture;

/// <summary>Reading a device export (FR-3.3): CSV and JSON, and the content checks of spec §2.6.</summary>
public sealed class PunchExportReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_CSV_export_is_read_by_header_name_in_any_column_order()
    {
        var export = await ReadAsync(
            "punches.csv",
            "﻿Device ID,external_ref,Employee-Code,punchtime,PunchType,Notes\r\n"
            + "GATE-1,100245, nw-001 ,2026-11-27 08:58:12,In,first\r\n"
            + "\r\n"
            + "GATE-1,100246,NW-002,2026-11-27 09:01:40,,\r\n");

        export.TotalRows.Should().Be(2);
        export.RowErrors.Should().BeEmpty();
        export.Rows.Should().Equal(
            new PunchExportRow(2, "nw-001", "2026-11-27 08:58:12", "In", "GATE-1", "100245"),
            new PunchExportRow(4, "NW-002", "2026-11-27 09:01:40", null, "GATE-1", "100246"));
    }

    [Fact]
    public async Task Quoted_CSV_fields_may_hold_commas_quotes_and_line_breaks()
    {
        var export = await ReadAsync(
            "punches.csv",
            "EmployeeCode,PunchTime,ExternalRef,DeviceId\n"
            + "NW-001,2026-11-27 08:58,\"a,b\",\"Gate \"\"North\"\"\"\n"
            + "NW-002,2026-11-27 09:00,\"two\nlines\",G\n"
            + "NW-003,2026-11-27 09:05,x,G");

        export.Rows.Select(r => (r.RowNumber, r.ExternalRef, r.DeviceId)).Should().Equal(
            (2, "a,b", "Gate \"North\""),
            (3, "two\nlines", "G"),
            (5, "x", "G"));
    }

    [Fact]
    public async Task A_CSV_row_with_the_wrong_number_of_fields_is_a_row_error()
    {
        var export = await ReadAsync("punches.csv", "EmployeeCode,PunchTime,ExternalRef\nNW-001,2026-11-27 08:58\nNW-002,2026-11-27 09:00,7\n");

        export.TotalRows.Should().Be(2);
        export.Rows.Should().ContainSingle().Which.EmployeeCode.Should().Be("NW-002");
        export.RowErrors.Should().ContainSingle().Which.Should().Be(
            new PunchImportError(2, null, null, "The row has 2 fields; the header has 3."));
    }

    [Theory]
    [InlineData("EmployeeCode,PunchTime\nNW-001,2026-11-27 08:58\n", "Missing: ExternalRef")]
    [InlineData("EmployeeCode,PunchTime,ExternalRef,Employee Code\n", "names the EmployeeCode column twice")]
    [InlineData("EmployeeCode,PunchTime,ExternalRef\nNW-001,\"2026-11-27,7\n", "never closed")]
    [InlineData("EmployeeCode,PunchTime,ExternalRef\nNW-001,2026\"11,7\n", "quote inside an unquoted field")]
    [InlineData("   \r\n", "empty")]
    public async Task A_malformed_CSV_file_is_refused_as_a_whole(string content, string problem)
    {
        var result = await PunchExportReader.ReadAsync(File("punches.csv", content), Ct);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Code.Should().Be("punch_import.invalid_file");
        result.Error.Message.Should().Contain(problem);
    }

    [Fact]
    public async Task A_JSON_export_is_an_array_of_punches_with_numbers_kept_as_written()
    {
        var export = await ReadAsync(
            "punches.json",
            """
            [
              { "employeeCode": "NW-001", "punchTime": "2026-11-27T02:58:12Z", "punchType": "I", "deviceId": "GATE-1", "externalRef": 100245, "temperature": 36.6 },
              { "EmployeeCode": "NW-002", "PunchTime": "2026-11-27 09:01", "external_ref": "A-7", "deviceId": null }
            ]
            """);

        export.RowErrors.Should().BeEmpty();
        export.Rows.Should().Equal(
            new PunchExportRow(1, "NW-001", "2026-11-27T02:58:12Z", "I", "GATE-1", "100245"),
            new PunchExportRow(2, "NW-002", "2026-11-27 09:01", null, null, "A-7"));
    }

    [Fact]
    public async Task A_JSON_export_may_wrap_the_array_in_a_punches_property()
    {
        var export = await ReadAsync("punches.json", """{ "device": "GATE-1", "Punches": [ { "employeeCode": "NW-001" }, 42 ] }""");

        export.TotalRows.Should().Be(2);
        export.Rows.Should().ContainSingle().Which.EmployeeCode.Should().Be("NW-001");
        export.RowErrors.Should().ContainSingle().Which.Message.Should().Be("Each punch must be a JSON object.");
    }

    [Fact]
    public async Task A_JSON_value_that_is_neither_text_nor_a_number_is_a_row_error()
    {
        var export = await ReadAsync("punches.json", """[ { "employeeCode": "NW-001", "externalRef": { "id": 1 } } ]""");

        export.Rows.Should().BeEmpty();
        export.RowErrors.Should().ContainSingle().Which.Should().Be(
            new PunchImportError(1, "NW-001", "ExternalRef", "ExternalRef must be a string or a number."));
    }

    [Theory]
    [InlineData("{ \"employeeCode\": \"NW-001\" }", "must be an array")]
    [InlineData("[ { ", "isn't valid JSON")]
    public async Task A_malformed_JSON_file_is_refused_as_a_whole(string content, string problem)
    {
        var result = await PunchExportReader.ReadAsync(File("punches.json", content), Ct);

        result.Error!.Message.Should().Contain(problem);
    }

    [Fact]
    public async Task Binary_content_is_refused_whatever_the_file_is_called()
    {
        // A ZIP (an .xlsx renamed .csv) starts PK\x03\x04 and is full of NUL bytes.
        var zip = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00 };
        var result = await PunchExportReader.ReadAsync(new UploadedFile("punches.csv", "text/csv", zip.Length, new MemoryStream(zip)), Ct);

        result.Error!.Message.Should().Be("The file isn't a text file.");
    }

    [Fact]
    public async Task Text_that_isnt_UTF8_is_refused()
    {
        // "Dhaka" with a Latin-1 é: a lone 0xE9 byte is not valid UTF-8.
        var latin1 = Encoding.Latin1.GetBytes("EmployeeCode,PunchTime,ExternalRef\nNW-001,2026-11-27 08:58,café\n");
        var result = await PunchExportReader.ReadAsync(new UploadedFile("punches.csv", "text/csv", latin1.Length, new MemoryStream(latin1)), Ct);

        result.Error!.Message.Should().Contain("isn't UTF-8 text");
    }

    [Fact]
    public async Task A_file_larger_than_the_cap_is_refused_even_if_it_claims_to_be_small()
    {
        var big = new byte[PunchImportLimits.MaxFileBytes + 10];
        big.AsSpan().Fill((byte)'a');
        var result = await PunchExportReader.ReadAsync(new UploadedFile("punches.csv", "text/csv", 100, new MemoryStream(big)), Ct);

        result.Error!.Message.Should().Contain("larger than 5 MB");
    }

    private static async Task<PunchExport> ReadAsync(string fileName, string content)
    {
        var result = await PunchExportReader.ReadAsync(File(fileName, content), Ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        return result.Value;
    }

    private static UploadedFile File(string fileName, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new UploadedFile(fileName, "text/plain", bytes.Length, new MemoryStream(bytes));
    }
}
