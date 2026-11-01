using System.Buffers.Binary;
using RecipesList.Core.Common;
using RecipesList.Core.Images;
using RecipesList.Infrastructure.Storage;

namespace RecipesList.IntegrationTests.Images;

/// <summary>Memory limits of the image pipeline (TECHNICAL §3.7, audit S3): pixel cap and the decode gate.</summary>
public sealed class ImagePipelineLimitTests
{
    [Fact]
    public void MaxSourcePixels_Is40Million() => ImageLimits.MaxSourcePixels.ShouldBe(40_000_000);

    [Fact]
    public async Task ProcessAsync_ImageOfExactlyTheLimit_IsAccepted()
    {
        // 8000 x 5000 = 40 million; a flat colour keeps the PNG small.
        var png = ImageFixtures.Png(8000, 5000);

        var result = await ImagePipeline.ProcessAsync(png, TestContext.Current.CancellationToken);

        (result.Width, result.Height).ShouldBe((1600, 1000));
    }

    [Fact]
    public async Task ProcessAsync_ImageAboveTheLimit_IsRejectedFromTheHeaderAlone()
    {
        // Only the signature and IHDR (10000 x 10000) exist, so the verdict can only come from the header.
        var bytes = PngHeaderOnly(10_000, 10_000);

        var error = await Should.ThrowAsync<DomainValidationException>(
            () => ImagePipeline.ProcessAsync(bytes, TestContext.Current.CancellationToken));

        error.Code.ShouldBe(ErrorCodes.ImageInvalidType);
    }

    [Fact]
    public async Task ProcessAsync_WhenBothPermitsAreTaken_WaitsUntilOneIsReleased()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImagePipeline.DecodeGate.WaitAsync(ct);
        await ImagePipeline.DecodeGate.WaitAsync(ct);
        Task<ProcessedImage> pending;
        try
        {
            pending = ImagePipeline.ProcessAsync(ImageFixtures.Png(16, 16), ct);
            await Task.Delay(300, ct);
            pending.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            ImagePipeline.DecodeGate.Release();
            ImagePipeline.DecodeGate.Release();
        }

        (await pending).Width.ShouldBe(16);
    }

    [Fact]
    public async Task ProcessAsync_CancelledWhileWaiting_ThrowsAndLeavesThePermitsAlone()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImagePipeline.DecodeGate.WaitAsync(ct);
        await ImagePipeline.DecodeGate.WaitAsync(ct);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pending = ImagePipeline.ProcessAsync(ImageFixtures.Png(16, 16), cts.Token);
            await cts.CancelAsync();
            await Should.ThrowAsync<OperationCanceledException>(() => pending);
        }
        finally
        {
            ImagePipeline.DecodeGate.Release();
            ImagePipeline.DecodeGate.Release();
        }

        // Both permits are back and a decode still works.
        (await ImagePipeline.ProcessAsync(ImageFixtures.Png(16, 16), ct)).Width.ShouldBe(16);
    }

    [Fact]
    public async Task ProcessAsync_WhenTheImageIsInvalid_ReleasesThePermit()
    {
        var ct = TestContext.Current.CancellationToken;
        var bad = ImageFixtures.Png(16, 16)[..40];

        for (var i = 0; i < 5; i++)
        {
            await Should.ThrowAsync<DomainValidationException>(() => ImagePipeline.ProcessAsync(bad, ct));
        }

        (await ImagePipeline.ProcessAsync(ImageFixtures.Png(16, 16), ct)).Width.ShouldBe(16);
    }

    private static byte[] PngHeaderOnly(int width, int height)
    {
        var chunk = new byte[4 + 13];
        "IHDR"u8.CopyTo(chunk);
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(4), width);
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(8), height);
        chunk[12] = 8; // bit depth
        chunk[13] = 2; // RGB
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(chunk));
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. chunk, .. crc];
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
