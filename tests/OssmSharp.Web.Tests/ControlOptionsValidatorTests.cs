using FastMoq;
using OssmSharp.Web.Models;
using Xunit;

namespace OssmSharp.Web.Tests;

public sealed class ControlOptionsValidatorTests : MockerTestBase<object>
{
    protected override Func<Mocker, object> CreateComponentAction => _ => new ControlOptionsValidator();

    private new ControlOptionsValidator Component => (ControlOptionsValidator)base.Component;

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void MissingDeviceIdentifierIsValid(string identifier)
    {
        var options = ValidOptions();
        options.DeviceIdentifier = identifier;

        var result = Component.Validate(null, options);

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData(49, false)]
    [InlineData(50, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void GuestControlCheckRangeIsValidated(int milliseconds, bool valid)
    {
        var options = ValidOptions();
        options.GuestControlCheckMilliseconds = milliseconds;

        var result = Component.Validate(null, options);

        Assert.Equal(valid, result.Succeeded);
    }

    private static ControlOptions ValidOptions() => new()
    {
        DeviceIdentifier = "device-1",
        GuestControlCheckMilliseconds = 100,
    };
}
