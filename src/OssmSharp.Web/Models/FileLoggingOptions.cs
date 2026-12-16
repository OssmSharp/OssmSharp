using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace OssmSharp.Web.Models;

/// <summary>
/// Configures structured file logging for a web application.
/// </summary>
public sealed record FileLoggingOptions
{
    /// <summary>
    /// Gets or sets the directory for daily, size-limited log files.
    /// </summary>
    [Required]
    public string Directory { get; set; } = string.Empty;
}

/// <summary>
/// Validates file logging settings without reflection in native builds.
/// </summary>
[OptionsValidator]
internal sealed partial class FileLoggingOptionsValidator : IValidateOptions<FileLoggingOptions>;
