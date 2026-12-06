using SgaPods.Core.Services;
using Xunit;

namespace SgaPods.Core.Tests;

public sealed class HandsfreeCliParserTests
{
    [Theory]
    [InlineData(0x6C12701E5B0EUL, true, "enable")]
    [InlineData(0x6C12701E5B0EUL, false, "disable")]
    [InlineData(0x000000000001UL, true, "enable")]
    public void BuildArgs_Formats12CharHexAndAction(ulong address, bool enable, string expectedAction)
    {
        string[] args = HandsfreeCliParser.BuildArgs(address, enable);

        Assert.Equal(3, args.Length);
        Assert.Equal("--set-handsfree", args[0]);
        Assert.Equal($"{address:X12}", args[1]);
        Assert.Equal(expectedAction, args[2]);
        Assert.True(HandsfreeCliParser.TryParse(args, out HandsfreeCliRequest? parsed));
        Assert.NotNull(parsed);
        Assert.Equal(address, parsed!.BluetoothAddress);
        Assert.Equal(enable, parsed.Enable);
    }

    [Fact]
    public void BuildArgs_ThrowsWhenAddressZero()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HandsfreeCliParser.BuildArgs(0, true));
    }

    [Theory]
    [InlineData(new string[] { "--set-handsfree", "6C12701E5B0E", "disable" }, 0x6C12701E5B0EUL, false)]
    [InlineData(new string[] { "--SET-HANDSFREE", "6c12701e5b0e", "ENABLE" }, 0x6C12701E5B0EUL, true)]
    public void TryParse_AcceptsValidArgs(string[] args, ulong expectedAddress, bool expectedEnable)
    {
        bool ok = HandsfreeCliParser.TryParse(args, out HandsfreeCliRequest? request);

        Assert.True(ok);
        Assert.NotNull(request);
        Assert.Equal(expectedAddress, request!.BluetoothAddress);
        Assert.Equal(expectedEnable, request.Enable);
    }

    [Fact]
    public void TryParse_RejectsNull()
    {
        bool ok = HandsfreeCliParser.TryParse(null, out HandsfreeCliRequest? request);

        Assert.False(ok);
        Assert.Null(request);
    }

    public static TheoryData<string[]> InvalidArgCases => new()
    {
        Array.Empty<string>(),
        new[] { "--smoke-test" },
        new[] { "--set-handsfree", "6C12701E5B0E" },
        new[] { "--set-handsfree", "6C12701E5B0E", "disable", "extra" },
        new[] { "--other", "6C12701E5B0E", "disable" },
        new[] { "--set-handsfree", "000000000000", "disable" },
        new[] { "--set-handsfree", "0", "disable" },
        new[] { "--set-handsfree", "6C:12:70:1E:5B:0E", "disable" },
        new[] { "--set-handsfree", "0x6C12701E5B0E", "disable" },
        new[] { "--set-handsfree", "6C12701E5B", "disable" },
        new[] { "--set-handsfree", "6C12701E5B0E11", "disable" },
        new[] { "--set-handsfree", "6C12701E5B0G", "disable" },
        new[] { "--set-handsfree", "6C12701E5B0E", "toggle" }
    };

    [Theory]
    [MemberData(nameof(InvalidArgCases))]
    public void TryParse_RejectsInvalidInputs(string[] args)
    {
        bool ok = HandsfreeCliParser.TryParse(args, out HandsfreeCliRequest? request);

        Assert.False(ok);
        Assert.Null(request);
    }
}
