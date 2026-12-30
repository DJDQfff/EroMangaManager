using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using UnoLibrary.Strings;

namespace UnoLibrary;

/// <summary>
/// 使用说明页面，将 UsageLong 文本按空行分段展示。
/// </summary>
public sealed partial class UsageDocumentPage : Page
{
    /// <summary>
    /// 使用说明展示界面
    /// </summary>
    public UsageDocumentPage()
    {
        InitializeComponent();
        LoadUsageDocument();
    }

    private void LoadUsageDocument()
    {
        var rawText = StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.UsageLong));
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return;
        }

        var lines = rawText
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .ToList();

        var firstLineIndex = lines.FindIndex(line => line.Length > 0);
        if (firstLineIndex < 0)
        {
            return;
        }

        var firstLine = lines[firstLineIndex];
        if (firstLine.EndsWith(':') || firstLine.EndsWith('：'))
        {
            TitleTextBlock.Text = firstLine.TrimEnd(':', '：').Trim();
            lines.RemoveRange(0, firstLineIndex + 1);
        }
        else
        {
            TitleTextBlock.Text = StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.Usage));
        }

        var paragraphLines = new List<string>();

        void FlushParagraph()
        {
            if (paragraphLines.Count == 0)
            {
                return;
            }

            ParagraphPanel.Children.Add(new TextBlock
            {
                Text = string.Join("\n", paragraphLines),
                Style = (Style)Resources["UsageBodyTextBlockStyle"],
            });
            paragraphLines.Clear();
        }

        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                FlushParagraph();
            }
            else
            {
                paragraphLines.Add(line);
            }
        }

        FlushParagraph();
    }
}
