using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace OssmSharp.Web.Models;

/// <summary>
/// Configures the two isolated loopback listeners owned by the single-process web host.
/// </summary>
public sealed record WebOptions : IValidatableObject
{
    /// <summary>
    /// Gets or sets the local user application port.
    /// </summary>
    [Range(1024, 65535)]
    public int AdminPort { get; set; } = 5002;

    /// <summary>
    /// Gets or sets the guest application port.
    /// </summary>
    [Range(1024, 65535)]
    public int GuestPort { get; set; } = 5001;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AdminPort == GuestPort)
        {
            yield return new("User and guest ports must be different.", [nameof(AdminPort), nameof(GuestPort)]);
        }
    }
}

/// <summary>
/// Validates host listener settings without reflection in native builds.
/// </summary>
[OptionsValidator]
public sealed partial class WebOptionsValidator : IValidateOptions<WebOptions>;
