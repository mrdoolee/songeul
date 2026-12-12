using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Songeul.Infrastructure.Export;
using Songeul.Infrastructure.Xlsx;

namespace Songeul.Infrastructure.Tests.Xlsx;

public sealed class TableXlsxWriterTests
{
    /// <summary>OCR 결과에 XML에 쓸 수 없는 글자가 섞여도 저장이 멈추지 않고, 그 글자만 빠진다.</summary>
    [Fact]
    public void Characters_xml_cannot_hold_are_dropped_instead_of_failing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"songeul-xlsx-{Guid.NewGuid():N}.xlsx");
        try
        {
            TableXlsxWriter.Write(path, [new ExportTable("표", ["답"], [["가\u0001나\u0008다￾"], ["\uD800짝없음"], ["줄\n바꿈\t탭 😀"], ["=1+1"]])]);
            using var doc = SpreadsheetDocument.Open(path, false);
            var cells = doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Cell>().Skip(1).Select(c => c.InnerText).ToList();
            Assert.Equal(["가나다", "짝없음", "줄\n바꿈\t탭 😀", "=1+1"], cells);
            Assert.DoesNotContain(doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<CellFormula>(), _ => true);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
