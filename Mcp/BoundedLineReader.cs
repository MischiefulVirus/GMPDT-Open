// SPDX-License-Identifier: MIT
#nullable enable
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone.Mcp;

internal sealed class BoundedLineReader(TextReader input, int limit)
{
    private readonly char[] buffer = new char[4096];
    private int offset, count;

    internal async ValueTask<string?> ReadLineAsync(CancellationToken token = default)
    {
        var line = new StringBuilder();
        while (true)
        {
            if (offset == count)
            {
                count = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                offset = 0;
                if (count == 0) return line.Length == 0 ? null : line.ToString();
            }

            int newline = Array.IndexOf(buffer, '\n', offset, count - offset);
            int end = newline < 0 ? count : newline;
            if (line.Length + end - offset > limit)
                throw new InvalidDataException("Message exceeds the character limit.");
            line.Append(buffer, offset, end - offset);
            offset = newline < 0 ? count : newline + 1;
            if (newline < 0) continue;
            if (line.Length > 0 && line[^1] == '\r') line.Length--;
            return line.ToString();
        }
    }
}
