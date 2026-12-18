using ExcursionSaaS.Application.Interfaces.Storage;
using ExcursionSaaS.Application.Services;
using NSubstitute;

namespace ExcursionSaaS.Tests.Unit;

public class LogoServiceTests
{
    private readonly ILogoStorage _storage = Substitute.For<ILogoStorage>();

    private Task<string> Upload(byte[] content) =>
        new LogoService(_storage).UploadLogoAsync(new MemoryStream(content), CancellationToken.None);

    public static TheoryData<byte[], string> ValidImages => new()
    {
        { [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], ".png" },
        { [0xFF, 0xD8, 0xFF, 0xE0], ".jpg" },
        { "RIFF0000WEBP"u8.ToArray(), ".webp" }
    };

    [Theory]
    [MemberData(nameof(ValidImages))]
    public async Task Extension_comes_from_the_file_signature(byte[] content, string extension)
    {
        await Upload(content);
        await _storage.Received(1).SaveAsync(Arg.Any<Stream>(), extension, Arg.Any<CancellationToken>());
    }

    public static TheoryData<byte[]> InvalidFiles => new()
    {
        Array.Empty<byte>(),
        "<svg onload=alert(1)>"u8.ToArray(),
        "RIFF0000WAVE"u8.ToArray(),
        new byte[] { 0x89, 0x50 }
    };

    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public async Task Other_content_is_rejected(byte[] content)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Upload(content));
        await _storage.DidNotReceiveWithAnyArgs().SaveAsync(default!, default!, default);
    }

    [Fact]
    public async Task Size_limit_is_two_megabytes()
    {
        var image = new byte[2 * 1024 * 1024 + 1];
        image[0] = 0xFF; image[1] = 0xD8; image[2] = 0xFF;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Upload(image));
        await Upload(image[..^1]);
    }
}
