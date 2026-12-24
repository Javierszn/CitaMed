using System.Globalization;
using System.Text;
using CitaMed.Application;
using ClosedXML.Excel;

namespace CitaMed.Infrastructure.Documents;

public sealed class CashExportService : ICashExportService
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public byte[] Csv(CashSummary summary)
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true))
        {
            writer.NewLine = "\r\n";
            Row(writer, "Tipo", "Desde", "Hasta", "Doctor", "Método", "Operaciones", "Importe MXN", "Folio", "Fecha local");
            var from = summary.From.ToString("yyyy-MM-dd", Invariant);
            var to = summary.To.ToString("yyyy-MM-dd", Invariant);
            Row(writer, "Total", from, to, "", "", Count(summary.Count), Amount(summary.Total), "", "");
            foreach (var method in summary.ByMethod)
                Row(writer, "Método", from, to, "", PdfDocumentService.PaymentLabel(method.Method),
                    Count(method.Count), Amount(method.Amount), "", "");
            foreach (var doctor in summary.ByDoctor)
            {
                Row(writer, "Doctor", from, to, doctor.Doctor, "", Count(doctor.Count), Amount(doctor.Amount), "", "");
                foreach (var method in doctor.ByMethod)
                    Row(writer, "Doctor y método", from, to, doctor.Doctor, PdfDocumentService.PaymentLabel(method.Method),
                        Count(method.Count), Amount(method.Amount), "", "");
            }

            foreach (var entry in summary.Entries)
                Row(writer, "Pago", from, to, entry.Doctor, PdfDocumentService.PaymentLabel(entry.Method), "1",
                    Amount(entry.Amount), entry.Id.ToString("D"),
                    TimeZoneInfo.ConvertTime(entry.PaidAt, ClinicClock.Zone).ToString("yyyy-MM-dd HH:mm:ss", Invariant));
        }
        return stream.ToArray();
    }

    public byte[] Excel(CashSummary summary)
    {
        using var workbook = new XLWorkbook();
        var totals = workbook.Worksheets.Add("Totales");
        Header(totals, "Desde", "Hasta", "Doctor", "Método", "Operaciones", "Importe MXN");
        var row = 2;
        SummaryRow(totals, row++, summary, "Total", "", summary.Count, summary.Total);
        foreach (var method in summary.ByMethod)
            SummaryRow(totals, row++, summary, "", PdfDocumentService.PaymentLabel(method.Method), method.Count, method.Amount);
        foreach (var doctor in summary.ByDoctor)
        {
            SummaryRow(totals, row++, summary, doctor.Doctor, "Total", doctor.Count, doctor.Amount);
            foreach (var method in doctor.ByMethod)
                SummaryRow(totals, row++, summary, doctor.Doctor, PdfDocumentService.PaymentLabel(method.Method), method.Count, method.Amount);
        }

        totals.Columns(1, 6).AdjustToContents();
        totals.Column(6).Style.NumberFormat.Format = "#,##0.00";

        var details = workbook.Worksheets.Add("Pagos");
        Header(details, "Folio", "Fecha local", "Doctor", "Método", "Importe MXN");
        row = 2;
        foreach (var entry in summary.Entries)
        {
            details.Cell(row, 1).Value = entry.Id.ToString("D");
            details.Cell(row, 2).Value = TimeZoneInfo.ConvertTime(entry.PaidAt, ClinicClock.Zone).DateTime;
            details.Cell(row, 3).Value = entry.Doctor;
            details.Cell(row, 4).Value = PdfDocumentService.PaymentLabel(entry.Method);
            details.Cell(row, 5).Value = entry.Amount;
            row++;
        }

        details.Column(2).Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
        details.Column(2).Width = 23;
        details.Column(5).Style.NumberFormat.Format = "#,##0.00";
        details.Columns(1, 1).AdjustToContents();
        details.Columns(3, 5).AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void SummaryRow(IXLWorksheet sheet, int row, CashSummary summary, string doctor, string method,
        int count, decimal amount)
    {
        sheet.Cell(row, 1).Value = summary.From.ToDateTime(TimeOnly.MinValue);
        sheet.Cell(row, 2).Value = summary.To.ToDateTime(TimeOnly.MinValue);
        sheet.Range(row, 1, row, 2).Style.DateFormat.Format = "yyyy-mm-dd";
        sheet.Cell(row, 3).Value = doctor;
        sheet.Cell(row, 4).Value = method;
        sheet.Cell(row, 5).Value = count;
        sheet.Cell(row, 6).Value = amount;
    }

    private static void Header(IXLWorksheet sheet, params string[] headings)
    {
        for (var i = 0; i < headings.Length; i++)
            sheet.Cell(1, i + 1).Value = headings[i];
        var header = sheet.Range(1, 1, 1, headings.Length);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#236A72");
        sheet.SheetView.FreezeRows(1);
    }

    private static void Row(TextWriter writer, params string[] values) => writer.WriteLine(string.Join(",", values.Select(Escape)));
    private static string Count(int value) => value.ToString(Invariant);
    private static string Amount(decimal value) => value.ToString("0.00", Invariant);

    private static string Escape(string value)
    {
        var trimmed = value.TrimStart();
        if ((trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@') ||
            (value.Length > 0 && value[0] is '\t' or '\r' or '\n'))
            value = "'" + value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
