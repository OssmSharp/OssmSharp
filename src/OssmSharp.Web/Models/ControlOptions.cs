using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace OssmSharp.Web.Models;

/// <summary>
/// Configures device selection and background Stop-retry timing for the control session.
/// </summary>
public sealed record ControlOptions
{
    /// <summary>
    /// Gets or sets the device identifier, or an empty value to discover the first available device on connection.
    /// </summary>
    public string DeviceIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how often a required Stop is retried, in milliseconds.
    /// </summary>
    [Range(50, 1000)]
    public int GuestControlCheckMilliseconds { get; set; } = 100;
}

/// <summary>
/// Validates control session settings without reflection in native builds.
/// </summary>
[OptionsValidator]
internal sealed partial class ControlOptionsValidator : IValidateOptions<ControlOptions>;
