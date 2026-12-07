using System.IO;
using System.Text;

namespace ClipForge.Helpers;

internal static class BoundedToolOutput
{
    internal sealed record Result(string Text, bool Truncated);

    // Keep at most limit characters while draining the entire pipe, even after
    // the limit. The prefix is useful for structured output and the tail for errors.
    internal static async Task<Result> ReadAsync(TextReader reader, int limit, bool keepTail)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var text = new StringBuilder(Math.Min(limit,4096));
        char[] chunk = new char[Math.Min(limit,4096)];
        bool truncated = false;
        int n;
        while ((n = await reader.ReadAsync(chunk.AsMemory()).ConfigureAwait(false)) != 0)
        {
            int room = limit - text.Length;
            if (n > room)
            {
                truncated = true;
                if (keepTail)
                {
                    text.Remove(0,n-room);
                    text.Append(chunk,0,n);
                }
                else if (room > 0) text.Append(chunk,0,room);
            }
            else text.Append(chunk,0,n);
        }
        return new(text.ToString(),truncated);
    }
}
