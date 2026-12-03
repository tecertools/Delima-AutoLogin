using Delima.Core.Store;
using Xunit;

namespace Delima.Core.Tests.Store;

public class UpdateLinkTests
{
    [Theory]
    [InlineData("https://drive.google.com/file/d/1AbCdEfGhIjKlMnOp/view?usp=sharing", "https://drive.google.com/uc?export=download&id=1AbCdEfGhIjKlMnOp")]
    [InlineData("https://drive.google.com/open?id=1AbCdEfGhIjKlMnOp", "https://drive.google.com/uc?export=download&id=1AbCdEfGhIjKlMnOp")]
    [InlineData("https://www.dropbox.com/s/abc/school.dlmpack?dl=0", "https://www.dropbox.com/s/abc/school.dlmpack?dl=1")]
    [InlineData("https://1drv.ms/u/s!abc", "https://1drv.ms/u/s!abc?download=1")]
    [InlineData("https://school.sharepoint.com/:u:/g/x?e=1", "https://school.sharepoint.com/:u:/g/x?e=1&download=1")]
    [InlineData("  https://example.com/school.dlmpack ", "https://example.com/school.dlmpack")]
    [InlineData(@"\\server\delima\school.dlmpack", @"\\server\delima\school.dlmpack")]
    public void ToDirectDownload_ConvertsShareLinks(string input, string expected) =>
        Assert.Equal(expected, UpdateLink.ToDirectDownload(input));

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("https://drive.google.com/file/d/x/view", true)]
    [InlineData(@"\\server\share\school.dlmpack", true)]
    [InlineData("http://example.com/school.dlmpack", false)]
    [InlineData("drive.google.com/file/d/x", false)]
    public void Validate_AcceptsHttpsAndUncOnly(string? input, bool ok) =>
        Assert.Equal(ok, UpdateLink.Validate(input) is null);
}
