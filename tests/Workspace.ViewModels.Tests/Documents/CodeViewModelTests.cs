using System.Text;
using Workspace.Core.Settings;
using Workspace.ViewModels.Documents;
using Workspace.ViewModels.Tests.Fakes;

namespace Workspace.ViewModels.Tests.Documents;

public sealed class CodeViewModelTests
{
    private readonly CodeViewModel _code = new(new TestOptionsMonitor<P4Options>(new P4Options()));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SetContent_Text_DecodesAndPicksTheLanguage()
    {
        await _code.SetContentAsync("Source/A.cpp", Encoding.UTF8.GetBytes("int a = 1;\n"), "text", ct: Ct);

        Assert.Equal("int a = 1;", _code.Text);
        Assert.Equal("cpp", _code.LanguageId);
        Assert.True(_code.ShowText);
        Assert.False(_code.ShowMetadata);
        Assert.False(_code.IsBinary);
        Assert.False(_code.IsOversized);
    }

    [Fact]
    public async Task SetContent_NulByte_ShowsTheBinaryCard()
    {
        await _code.SetContentAsync("Bin/data.bin", [1, 0, 2], "text", ct: Ct);

        Assert.True(_code.IsBinary);
        Assert.True(_code.ShowMetadata);
        Assert.False(_code.ShowText);
        Assert.Equal("Binary file", _code.MetadataTitle);
        Assert.Equal("3 B (3 bytes)", _code.MetadataSize);
    }

    [Theory]
    [InlineData("binary")]
    [InlineData("ubinary+l")]
    [InlineData("apple")]
    [InlineData("resource")]
    public async Task SetContent_BinaryServerType_ShowsTheCard(string type)
    {
        await _code.SetContentAsync("file.dat", Encoding.UTF8.GetBytes("looks like text"), type, ct: Ct);

        Assert.True(_code.IsBinary);
        Assert.Equal(type, _code.MetadataType);
    }

    [Fact]
    public async Task SetContent_Utf16Bom_IsNotBinary()
    {
        await _code.SetContentAsync("Docs/utf16.txt", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("utf16 file\n")], "utf16", ct: Ct);

        Assert.False(_code.IsBinary);
        Assert.Equal("utf16 file", _code.Text);
    }

    [Fact]
    public async Task SetContent_OverFiveMegabytes_ShowsTheOversizeCard()
    {
        var bytes = new byte[CodeViewModel.MaxTextFileBytes + 1];
        Array.Fill(bytes, (byte)'a');

        await _code.SetContentAsync("big.txt", bytes, "text", ct: Ct);

        Assert.True(_code.IsOversized);
        Assert.False(_code.IsBinary);
        Assert.Equal("File too large to display", _code.MetadataTitle);
        Assert.Equal("", _code.Text);
    }

    [Theory]
    [InlineData("a.h", "cpp")]
    [InlineData("a.inl", "cpp")]
    [InlineData("a.uproject", "json")]
    [InlineData("a.uplugin", "json")]
    [InlineData("a.ini", "ini")]
    [InlineData("a.unknown", "plaintext")]
    [InlineData("no-extension", "plaintext")]
    public void GetLanguageId_MapsKnownExtensions(string name, string expected) =>
        Assert.Equal(expected, CodeViewModel.GetLanguageId(name));
}
