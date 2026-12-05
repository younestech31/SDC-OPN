using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Desktop;

public static class PromoterPaymentReportPrinter
{
    public static bool Print(PromoterPaymentReportSnapshot report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var lineTotal = report.Lines.Aggregate(
            0L, (sum, line) => checked(sum + line.ProposedAmountCentimes));
        if (report.Lines.Count == 0
            || lineTotal != report.TotalAmountCentimes
            || lineTotal != report.Cheque.AmountCentimes)
            throw new InvalidDataException("The approved report total must equal the promoter cheque amount.");

        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true)
            return false;

        var document = BuildDocument(report);
        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        dialog.PrintDocument(paginator, $"ComptaOPN — تقرير دفعة المرقي — {report.Cheque.ChequeNumber}");
        return true;
    }

    private static FlowDocument BuildDocument(PromoterPaymentReportSnapshot report)
    {
        var document = new FlowDocument
        {
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = new FontFamily("Arial"),
            FontSize = 9,
            PageWidth = 1122.5,
            PageHeight = 793.7,
            PagePadding = new Thickness(28),
            ColumnWidth = 1066.5,
            IsColumnWidthFlexible = false
        };

        document.Blocks.Add(new Paragraph(new Run("تقرير تفصيلي لدفعة المرقي العقاري"))
        {
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        });

        document.Blocks.Add(new Paragraph(new Run(
            $"المرقي: {report.PromoterName}    |    الحساب: {BidiFormat.Ltr(report.TreasuryAccountCode.ToString())}    |    الفترة: {FormatDate(report.PeriodStart)} — {FormatDate(report.PeriodEnd)}"))
        {
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 2)
        });
        document.Blocks.Add(new Paragraph(new Run(
            $"رقم الشيك: {BidiFormat.Ltr(report.Cheque.ChequeNumber)}    |    تاريخه: {FormatDate(report.Cheque.ChequeDate)}    |    المستفيد: {report.Cheque.PayeeName}"))
        {
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 2)
        });
        document.Blocks.Add(new Paragraph(new Run(
            $"مبلغ الشيك: {BidiFormat.CentimesCurrency(report.Cheque.AmountCentimes)}    |    تاريخ الاعتماد: {BidiFormat.Timestamp(report.ApprovedAtUtc.ToLocalTime())}"))
        {
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 2, 0, 10)
        });

        var table = new Table
        {
            CellSpacing = 0,
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(0.6)
        };
        for (var index = 0; index < 8; index++)
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });

        var header = new TableRow();
        foreach (var label in new[]
        {
            "الزبون", "ملف التوثيق", "المشروع / الوحدة", "مصدر المبلغ",
            "مصدر التمويل ومرجعه", "مرجع المقبوض", "التواريخ", "المبالغ (دج)"
        })
            header.Cells.Add(CreateCell(label, true));
        var headerGroup = new TableRowGroup();
        headerGroup.Rows.Add(header);
        table.RowGroups.Add(headerGroup);

        var body = new TableRowGroup();
        foreach (var line in report.Lines)
        {
            var isDepositNet = line.SourceType == PromoterPaymentCandidateSourceType.DepositNet;
            var sourceType = line.SourceType switch
            {
                PromoterPaymentCandidateSourceType.BankLoanAllocation => "قرض بنكي محصّل",
                PromoterPaymentCandidateSourceType.DepositNet => "صافي وديعة",
                _ => "مقبوض زبون"
            };
            var funding = string.Join(" — ", new[]
            {
                line.FundingPartyName,
                line.FundingReference
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            var dates = isDepositNet
                ? $"تاريخ الوديعة: {FormatDate(line.SourceDate)}\nالتخصيص: غير منطبق"
                : $"التحصيل: {FormatDate(line.SourceDate)}\nالتخصيص: {FormatDate(line.AllocationDate)}";
            var amounts = isDepositNet
                ? $"أصل الوديعة: {FormatMoney(line.SourceAmountCentimes)}\n"
                    + $"الضريبة: {FormatMoney(line.CorrectedAtApprovalCentimes ?? line.CorrectedAmountCentimes)}\n"
                    + $"صافي الوديعة المعتمد: {FormatMoney(line.ProposedAmountCentimes)}"
                : $"المصدر: {FormatMoney(line.SourceAmountCentimes)}\n"
                    + $"التخصيص: {FormatMoney(line.OriginalAllocatedAmountCentimes)}\n"
                    + $"التصحيح: {FormatMoney(line.CorrectedAtApprovalCentimes ?? line.CorrectedAmountCentimes)}\n"
                    + $"المحجوز سابقاً: {FormatMoney(line.ReservedAtApprovalCentimes ?? line.ReservedBeforeDraftCentimes)}\n"
                    + $"المعتمد: {FormatMoney(line.ProposedAmountCentimes)}";

            var row = new TableRow();
            row.Cells.Add(CreateCell(line.ClientName ?? "وديعة"));
            row.Cells.Add(CreateCell(line.OfficeFileReference));
            row.Cells.Add(CreateCell($"{line.ProjectReference ?? "—"}\n{line.PropertyUnitReference ?? "—"}"));
            row.Cells.Add(CreateCell(sourceType));
            row.Cells.Add(CreateCell(string.IsNullOrWhiteSpace(funding) ? "—" : funding));
            row.Cells.Add(CreateCell(line.SourceReference));
            row.Cells.Add(CreateCell(dates));
            row.Cells.Add(CreateCell(amounts));
            body.Rows.Add(row);
        }
        table.RowGroups.Add(body);
        document.Blocks.Add(table);

        document.Blocks.Add(new Paragraph(new Run(
            $"الإجمالي المعتمد: {BidiFormat.CentimesCurrency(report.TotalAmountCentimes)}    =    مبلغ الشيك: {BidiFormat.CentimesCurrency(report.Cheque.AmountCentimes)}"))
        {
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 12, 0, 4)
        });
        document.Blocks.Add(new Paragraph(new Run(
            $"مرجع الدفعة: {BidiFormat.Ltr(report.BatchId.ToString("D"))}    |    أُعدّ هذا التقرير من اللقطة الثابتة للدفعة المعتمدة."))
        {
            FontSize = 8,
            Foreground = Brushes.DimGray,
            Margin = new Thickness(0, 4, 0, 0)
        });

        return document;
    }

    private static TableCell CreateCell(string value, bool header = false)
    {
        var cell = new TableCell(new Paragraph(new Run(value))
        {
            Margin = new Thickness(1),
            FontSize = header ? 9 : 8,
            FontWeight = header ? FontWeights.Bold : FontWeights.Normal,
            TextAlignment = TextAlignment.Right
        })
        {
            Padding = new Thickness(4),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(0.35),
            Background = header ? Brushes.LightGray : Brushes.Transparent
        };
        return cell;
    }

    private static string FormatMoney(long centimes) =>
        BidiFormat.Centimes(centimes);

    private static string FormatDate(DateOnly? date) =>
        BidiFormat.Date(date);
}
