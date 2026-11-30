using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
namespace TechForge.App;

/// <summary>Small safe Markdown subset. No HTML, XAML evaluation, scripts, or remote image loading.</summary>
public sealed class MarkdownBlock : TextBlock
{
    public static readonly DependencyProperty MarkdownProperty=DependencyProperty.Register(nameof(Markdown),typeof(string),typeof(MarkdownBlock),new PropertyMetadata("",Changed));
    public string Markdown {get=>(string)GetValue(MarkdownProperty);set=>SetValue(MarkdownProperty,value);}
    private static void Changed(DependencyObject target,DependencyPropertyChangedEventArgs args)
    {
        var block=(MarkdownBlock)target;block.Inlines.Clear();block.TextWrapping=TextWrapping.Wrap;
        foreach(var original in (args.NewValue as string??"").Replace("\r\n","\n").Split('\n'))
        {
            var line=original;var heading=line.StartsWith('#');if(heading)line=line.TrimStart('#',' ');
            if(line.StartsWith("- ")||line.StartsWith("* "))line="• "+line[2..];
            foreach(var part in Regex.Split(line,@"(\*\*.*?\*\*|`[^`]+`)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50)))
            {
                var run=new Run(part);
                if(part.StartsWith("**")&&part.EndsWith("**")&&part.Length>=4){run.Text=part[2..^2];run.FontWeight=FontWeights.SemiBold;}
                else if(part.StartsWith('`')&&part.EndsWith('`')&&part.Length>=2){run.Text=part[1..^1];run.FontFamily=new System.Windows.Media.FontFamily("Consolas");}
                if(heading){run.FontWeight=FontWeights.SemiBold;run.FontSize=16;}block.Inlines.Add(run);
            }
            block.Inlines.Add(new LineBreak());
        }
    }
}
