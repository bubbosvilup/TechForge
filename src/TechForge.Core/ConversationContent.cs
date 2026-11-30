namespace TechForge.Core;

public sealed record ConversationSegment(string Text, bool IsCode);

/// <summary>Plain text and fenced code only. Content is never interpreted as executable instructions.</summary>
public static class ConversationContent
{
    public static IReadOnlyList<ConversationSegment> Parse(string content, MessageContentType type)
    {
        if (type == MessageContentType.Command) return [new(content, true)];
        var result = new List<ConversationSegment>();
        var buffer = new List<string>();
        var code = false;
        foreach (var line in content.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                Flush(); code = !code;
            }
            else buffer.Add(line);
        }
        Flush();
        return result.Count == 0 ? [new(content, false)] : result;
        void Flush()
        {
            if (buffer.Count > 0) { result.Add(new(string.Join('\n',buffer), code)); buffer.Clear(); }
        }
    }
}
