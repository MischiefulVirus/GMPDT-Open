// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.Json;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationTransportPolicyTests
{
    [Fact]
    public async Task ReplyUsesOneUtf8JsonLine()
    {
        using var output = new MemoryStream();
        await AutomationServer.WriteReplyAsync(output, new { ok = true, value = "café" },
            TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        byte[] bytes = output.ToArray();
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.Equal(1, bytes.Count(value => value == (byte)'\n'));
        using var document = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
        Assert.True(document.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("café", document.RootElement.GetProperty("value").GetString());
    }

    [Fact]
    public async Task ReplyHasItsOwnDeadlineWhenAWriteIsStillPending()
    {
        using var output = new PendingOutputStream();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AutomationServer.WriteReplyAsync(output, new { ok = true }, TimeSpan.FromMilliseconds(150), stop.Token)
                .WaitAsync(TimeSpan.FromSeconds(5), stop.Token));
        Assert.False(stop.IsCancellationRequested);
    }

    [Fact]
    public async Task ClosingTheServerCancelsTheReplyWithoutWritingIt()
    {
        using var output = new MemoryStream();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AutomationServer.WriteReplyAsync(output, new { ok = true }, TimeSpan.FromSeconds(30), stop.Token));
        Assert.Equal(0, output.Length);
    }

    private sealed class PendingOutputStream : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
    }
}
