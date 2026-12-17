using System.ComponentModel.DataAnnotations;
using FastMoq;
using OssmSharp.Web.Models;
using Xunit;

namespace OssmSharp.Web.Tests;

public sealed class WebOptionsTests : MockerTestBase<WebOptions>
{
    [Fact]
    public void DefaultPortsMatchTheStandaloneLauncher()
    {
        Assert.Equal(5002, Component.AdminPort);
        Assert.Equal(5001, Component.GuestPort);
    }

    [Theory]
    [InlineData(5001, 5001)]
    [InlineData(5002, 5002)]
    [InlineData(1023, 5001)]
    [InlineData(65536, 5001)]
    [InlineData(5002, 0)]
    public void InvalidOrDuplicatePortsAreRejected(int adminPort, int guestPort)
    {
        Component.AdminPort = adminPort;
        Component.GuestPort = guestPort;
        List<ValidationResult> errors = [];

        Assert.False(Validator.TryValidateObject(Component, new ValidationContext(Component), errors, validateAllProperties: true));
        Assert.NotEmpty(errors);
        Assert.True(new WebOptionsValidator().Validate(null, Component).Failed);
    }
}
