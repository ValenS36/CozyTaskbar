using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using CozyHouse.App.Productivity;
using Xunit;

namespace CozyHouse.App.Tests.Productivity;

public class MarkdownFlowDocumentBuilderTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n\t  \n")]
    public void Build_NullOrEmptyOrWhitespace_ReturnsEmptyValidFlowDocument(string? input)
    {
        RunOnSta(() =>
        {
            FlowDocument document = MarkdownFlowDocumentBuilder.Build(input!);

            Assert.NotNull(document);
            Assert.Empty(document.Blocks);
            AssertBrushColor(document.Foreground, 0xF2, 0xDE, 0xC4);
        });
    }

    [Fact]
    public void Build_FullMarkdownSample_ProducesExpectedBlocksInlinesAndCozyPalette()
    {
        RunOnSta(() =>
        {
            string markdown = string.Join(
                "\n",
                "# Judul",
                "",
                "Paragraf dengan **tebal**, *miring*, dan `kode`.",
                "",
                "- Satu",
                "- Dua",
                "",
                "1. Pertama",
                "2. Kedua",
                "",
                "---",
                "",
                "> Kutipan",
                "",
                "```",
                "int x = 1;",
                "```");

            FlowDocument document = MarkdownFlowDocumentBuilder.Build(markdown);
            Block[] blocks = document.Blocks.ToArray();

            Assert.Equal(7, blocks.Length);

            var heading = Assert.IsType<Paragraph>(blocks[0]);
            Assert.Equal("Judul", GetText(heading));
            AssertBrushColor(heading.Foreground, 0xF2, 0xC9, 0x6B);

            var paragraph = Assert.IsType<Paragraph>(blocks[1]);
            Assert.Equal("Paragraf dengan tebal, miring, dan kode.", GetText(paragraph));
            AssertBrushColor(paragraph.Foreground, 0xF2, 0xDE, 0xC4);
            Assert.Contains(paragraph.Inlines, inline => inline is Bold b && GetText(b) == "tebal");
            Assert.Contains(paragraph.Inlines, inline => inline is Italic i && GetText(i) == "miring");
            Run codeRun = Assert.Single(
                paragraph.Inlines.OfType<Run>(),
                r => r.Text == "kode");
            AssertBrushColor(codeRun.Background, 0x1E, 0x13, 0x10);

            var bulletList = Assert.IsType<List>(blocks[2]);
            Assert.Equal(TextMarkerStyle.Disc, bulletList.MarkerStyle);
            Assert.Equal(2, bulletList.ListItems.Count);
            Assert.Equal(["Satu", "Dua"], bulletList.ListItems.Select(GetListItemText).ToArray());

            var orderedList = Assert.IsType<List>(blocks[3]);
            Assert.Equal(TextMarkerStyle.Decimal, orderedList.MarkerStyle);
            Assert.Equal(2, orderedList.ListItems.Count);
            Assert.Equal(["Pertama", "Kedua"], orderedList.ListItems.Select(GetListItemText).ToArray());

            var rule = Assert.IsType<Paragraph>(blocks[4]);
            AssertBrushColor(rule.BorderBrush, 0x4E, 0x30, 0x22);
            Assert.True(rule.BorderThickness.Bottom > 0);

            var quote = Assert.IsType<Paragraph>(blocks[5]);
            Assert.Equal("Kutipan", GetText(quote));
            AssertBrushColor(quote.BorderBrush, 0xB8, 0x98, 0x78);
            AssertBrushColor(quote.Foreground, 0xB8, 0x98, 0x78);
            Assert.True(quote.BorderThickness.Left > 0);

            var codeBlock = Assert.IsType<Paragraph>(blocks[6]);
            Assert.Equal("int x = 1;", GetText(codeBlock));
            AssertBrushColor(codeBlock.Background, 0x1E, 0x13, 0x10);
            AssertBrushColor(codeBlock.Foreground, 0xF2, 0xDE, 0xC4);

            string fullText = new TextRange(document.ContentStart, document.ContentEnd).Text;
            Assert.Contains("Judul", fullText);
            Assert.Contains("tebal", fullText);
            Assert.Contains("miring", fullText);
            Assert.Contains("kode", fullText);
            Assert.Contains("Satu", fullText);
            Assert.Contains("Dua", fullText);
            Assert.Contains("Pertama", fullText);
            Assert.Contains("Kedua", fullText);
            Assert.Contains("Kutipan", fullText);
            Assert.Contains("int x = 1;", fullText);
        });
    }

    [Fact]
    public void Build_HeadingLevelsAndAsteriskBullets_ApplyHierarchyAndDiscMarkers()
    {
        RunOnSta(() =>
        {
            string markdown = "# H1\n## H2\n### H3\n* Alpha\n* Beta";

            FlowDocument document = MarkdownFlowDocumentBuilder.Build(markdown);
            Block[] blocks = document.Blocks.ToArray();

            Assert.Equal(4, blocks.Length);
            var h1 = Assert.IsType<Paragraph>(blocks[0]);
            var h2 = Assert.IsType<Paragraph>(blocks[1]);
            var h3 = Assert.IsType<Paragraph>(blocks[2]);
            var list = Assert.IsType<List>(blocks[3]);

            Assert.True(h1.FontSize > h2.FontSize);
            Assert.True(h2.FontSize > h3.FontSize);
            AssertBrushColor(h1.Foreground, 0xF2, 0xC9, 0x6B);
            AssertBrushColor(h2.Foreground, 0xF2, 0xC9, 0x6B);
            AssertBrushColor(h3.Foreground, 0xF2, 0xC9, 0x6B);

            Assert.Equal(TextMarkerStyle.Disc, list.MarkerStyle);
            Assert.Equal(["Alpha", "Beta"], list.ListItems.Select(GetListItemText).ToArray());
        });
    }

    [Fact]
    public void Build_HandlesCrlfAndUnclosedCodeAndInlineMarkersWithoutThrowing()
    {
        RunOnSta(() =>
        {
            string markdown =
                "# Catatan\r\n" +
                "\r\n" +
                "Teks **tak tertutup dan *miring tak tertutup dan `kode tak tertutup\r\n" +
                "\r\n" +
                "```csharp\r\n" +
                "var x = 42;\r\n" +
                "Console.WriteLine(x);";

            FlowDocument document = MarkdownFlowDocumentBuilder.Build(markdown);
            Block[] blocks = document.Blocks.ToArray();

            Assert.Equal(3, blocks.Length);
            var heading = Assert.IsType<Paragraph>(blocks[0]);
            Assert.Equal("Catatan", GetText(heading));

            var paragraph = Assert.IsType<Paragraph>(blocks[1]);
            Assert.Equal("Teks **tak tertutup dan *miring tak tertutup dan `kode tak tertutup", GetText(paragraph));

            var codeBlock = Assert.IsType<Paragraph>(blocks[2]);
            AssertBrushColor(codeBlock.Background, 0x1E, 0x13, 0x10);
            Assert.Contains("var x = 42;", GetText(codeBlock));
            Assert.Contains("Console.WriteLine(x);", GetText(codeBlock));
        });
    }

    [Fact]
    public void Build_FreezesStaticBrushesAcrossSeparateStaThreads()
    {
        void VerifyOnFreshSta()
        {
            RunOnSta(() =>
            {
                FlowDocument doc = MarkdownFlowDocumentBuilder.Build("# H\n\n`c`\n\n> q\n\n---\n\n```\ncode\n```");
                AssertFrozen(doc.Foreground);

                foreach (Block block in doc.Blocks)
                {
                    AssertFrozen(block.Foreground);
                    AssertFrozen(block.Background);
                    AssertFrozen(block.BorderBrush);
                    if (block is Paragraph p)
                    {
                        foreach (Inline inline in p.Inlines)
                        {
                            AssertFrozen(inline.Foreground);
                            AssertFrozen(inline.Background);
                        }
                    }
                }
            });
        }

        VerifyOnFreshSta();
        VerifyOnFreshSta();
    }

    [Fact]
    public void Build_SupportsNestedBoldItalicAndInlineCodeInsideHeadingAndList()
    {
        RunOnSta(() =>
        {
            string markdown = "## Judul **Aksen** dan `tag`\n- Item ***tebal miring***\n> Kutip *miring*";

            FlowDocument document = MarkdownFlowDocumentBuilder.Build(markdown);
            Block[] blocks = document.Blocks.ToArray();

            Assert.Equal(3, blocks.Length);
            var heading = Assert.IsType<Paragraph>(blocks[0]);
            Assert.Contains(heading.Inlines, i => i is Bold b && GetInlineText(b) == "Aksen");
            Assert.Contains(heading.Inlines, i => i is Run r && r.Text == "tag");

            var list = Assert.IsType<List>(blocks[1]);
            Assert.Equal(["Item tebal miring"], list.ListItems.Select(GetListItemText).ToArray());
            var listParagraph = Assert.IsType<Paragraph>(Assert.Single(list.ListItems.First().Blocks));
            Bold nestedBold = Assert.Single(listParagraph.Inlines.OfType<Bold>());
            Assert.Contains(nestedBold.Inlines, i => i is Italic it && GetInlineText(it) == "tebal miring");

            var quote = Assert.IsType<Paragraph>(blocks[2]);
            Assert.Contains(quote.Inlines, i => i is Italic it && GetInlineText(it) == "miring");
        });
    }

    private static string GetListItemText(ListItem item)
    {
        var paragraph = Assert.IsType<Paragraph>(Assert.Single(item.Blocks));
        return string.Concat(paragraph.Inlines.Select(GetInlineText));
    }

    private static string GetInlineText(Inline inline) => inline switch
    {
        Run run => run.Text,
        Span span => string.Concat(span.Inlines.Select(GetInlineText)),
        LineBreak => "\n",
        _ => GetText(inline)
    };

    private static string GetText(TextElement element) =>
        new TextRange(element.ContentStart, element.ContentEnd).Text;

    private static void AssertBrushColor(Brush? brush, byte r, byte g, byte b)
    {
        var solid = Assert.IsType<SolidColorBrush>(brush);
        Assert.Equal(Color.FromRgb(r, g, b), solid.Color);
    }

    private static void AssertFrozen(Brush? brush)
    {
        if (brush is SolidColorBrush solid)
        {
            Assert.True(solid.IsFrozen);
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
