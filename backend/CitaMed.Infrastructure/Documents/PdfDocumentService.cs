using System.Globalization;
using CitaMed.Application;
using CitaMed.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace CitaMed.Infrastructure.Documents;

public sealed class PdfDocumentService : IPdfDocumentService
{
    private static readonly CultureInfo Mexico = CultureInfo.GetCultureInfo("es-MX");

    public byte[] Prescription(PrescriptionDocument document) =>
        Create("Receta médica", document.Clinic, document.ClinicAddress, body =>
        {
            body.Item().Text($"Fecha: {FormatDate(document.Date)}");
            body.Item().Text($"Médico: {document.Doctor} · Cédula profesional: {document.ProfessionalLicense}");
            body.Item().Text($"Paciente: {document.Patient}");
            body.Item().Text($"Alergias: {document.Allergies ?? "Sin registro"}");

            foreach (var item in document.Items)
            {
                body.Item().PaddingTop(8).BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingBottom(6).Column(med =>
                {
                    med.Item().Text(item.Medication).SemiBold();
                    med.Item().Text($"Dosis: {item.Dosage} · Frecuencia: {item.Frequency} · Duración: {item.Duration}");
                    if (!string.IsNullOrWhiteSpace(item.Instructions))
                        med.Item().Text(item.Instructions);
                });
            }

            body.Item().PaddingTop(24).Text("Firma del profesional: ______________________________");
        });

    public byte[] Receipt(ReceiptDocument document) =>
        Create("Recibo de pago", document.Clinic, document.ClinicAddress, body =>
        {
            body.Item().Text($"Folio: {document.Id:D}");
            body.Item().Text($"Fecha de pago: {FormatDate(document.PaidAt)}");
            body.Item().Text($"Paciente: {document.Patient}");
            body.Item().Text($"Médico: {document.Doctor}");
            body.Item().Text($"Concepto: {document.Concept}");
            body.Item().Text($"Forma de pago: {PaymentLabel(document.Method)}");
            if (!string.IsNullOrWhiteSpace(document.Reference))
                body.Item().Text($"Referencia: {document.Reference}");
            body.Item().PaddingTop(12).Text($"Total pagado: {document.Amount.ToString("C2", Mexico)} {Money.Currency}")
                .FontSize(16).SemiBold();
        });

    public byte[] CashReport(string clinic, string address, CashSummary summary) =>
        Create("Corte de caja", clinic, address, body =>
        {
            body.Item().Text($"Del {summary.From:dd/MM/yyyy} al {summary.To:dd/MM/yyyy} · Hora de la Ciudad de México");
            body.Item().Text($"Total cobrado · {MoneyText(summary.Total)} · {summary.Count} pagos").FontSize(15).SemiBold();
            foreach (var method in summary.ByMethod)
                body.Item().Text($"{PaymentLabel(method.Method)} · {method.Count} pagos · {MoneyText(method.Amount)}");

            body.Item().PaddingTop(8).Text("Totales por doctor").SemiBold();
            foreach (var doctor in summary.ByDoctor)
            {
                body.Item().Text($"{doctor.Doctor} · {doctor.Count} pagos · {MoneyText(doctor.Amount)}");
                body.Item().Text(string.Join("  /  ", doctor.ByMethod.Select(x => $"{PaymentLabel(x.Method)} {MoneyText(x.Amount)}")))
                    .FontSize(9).FontColor(Colors.Grey.Darken2);
            }

            if (summary.Entries.Count == 0)
            {
                body.Item().Text("No hay pagos registrados en el periodo.");
                return;
            }

            body.Item().PaddingTop(8).Text("Detalle de pagos").SemiBold();
            body.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(1.3f);
                    columns.RelativeColumn(1.3f);
                });
                table.Header(header =>
                {
                    foreach (var name in new[] { "Fecha", "Doctor", "Método", "Importe" })
                        header.Cell().Background(Colors.Grey.Lighten3).Padding(5).Text(name).SemiBold();
                });
                foreach (var payment in summary.Entries)
                {
                    foreach (var value in new[] { FormatDate(payment.PaidAt), payment.Doctor, PaymentLabel(payment.Method), MoneyText(payment.Amount) })
                        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text(value).FontSize(9);
                }
            });
        });

    private static string MoneyText(decimal amount) => $"{amount.ToString("C2", Mexico)} {Money.Currency}";

    internal static string PaymentLabel(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "Efectivo",
        PaymentMethod.Card => "Tarjeta",
        PaymentMethod.Transfer => "Transferencia",
        _ => throw new ArgumentOutOfRangeException(nameof(method))
    };

    private static string FormatDate(DateTimeOffset date) =>
        TimeZoneInfo.ConvertTime(date, ClinicClock.Zone).ToString("dd/MM/yyyy HH:mm", Mexico);

    private static byte[] Create(string title, string clinic, string address, Action<ColumnDescriptor> content) =>
        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.Letter);
                page.Margin(42);
                page.DefaultTextStyle(x => x.FontSize(11));
                page.Header().Column(header =>
                {
                    header.Item().Text(clinic).FontSize(18).SemiBold().FontColor(Colors.Teal.Darken3);
                    header.Item().Text(address);
                });
                page.Content().PaddingVertical(20).Column(body =>
                {
                    body.Spacing(8);
                    body.Item().Text(title).FontSize(23).SemiBold();
                    content(body);
                });
                page.Footer().AlignRight().Text(text =>
                {
                    text.Span("Página ");
                    text.CurrentPageNumber();
                    text.Span(" de ");
                    text.TotalPages();
                });
            });
        }).WithMetadata(new DocumentMetadata { Title = title, Author = clinic }).GeneratePdf();
}
