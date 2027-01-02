set shell := ["pwsh", "-NoLogo", "-NoProfile", "-CommandWithArgs"]
set positional-arguments

export WORKBENCH_UPGRADE_TOOLCHAINS := 'dotnet'
import? '~/.config/workbench/upgrade.just'

[private]
default:
    @just --list

# Build and start the single-process web host (supports --dry-run)
run *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $forward = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    if ($dryRun) { $forward += '-WhatIf' }; \
    & pwsh -NoLogo -NoProfile -File ./run.ps1 @forward; \
    exit $LASTEXITCODE

# Build the solution (supports --dry-run)
build *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $forward = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    $cmd = @('build', 'OssmSharp.slnx') + $forward; \
    if ($dryRun) { Write-Information "What if: dotnet $($cmd -join ' ')" -InformationAction Continue; exit 0 }; \
    & dotnet @cmd; \
    exit $LASTEXITCODE

# Publish native CLI and Web binaries with warnings as errors (supports --dry-run)
publish *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $forward = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    $profile = if ($IsWindows) { 'win-x64' } elseif ($IsMacOS) { 'osx-arm64' } else { throw 'Windows or macOS is required.' }; \
    $tfm = if ($IsWindows) { 'net11.0-windows10.0.19041.0' } else { 'net11.0-macos27.2' }; \
    foreach ($app in @('OssmSharp.Cli', 'OssmSharp.Web')) { \
        $cmd = @('publish', "src/$app/$app.csproj", '-f', $tfm, "-p:PublishProfile=$profile") + $forward; \
        if ($dryRun) { Write-Information "What if: dotnet $($cmd -join ' ')" -InformationAction Continue; continue }; \
        Write-Information "==> Publish $app ($profile)" -InformationAction Continue; \
        & dotnet @cmd; \
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } \
    }

# Check compiler and Roslyn analyzer warnings without modifying files (supports --dry-run)
lint *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $forward = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    foreach ($proj in @('src/OssmSharp.Runtime.Oem/OssmSharp.Runtime.Oem.csproj', 'src/OssmSharp.Cli/OssmSharp.Cli.csproj', 'src/OssmSharp.Web/OssmSharp.Web.csproj')) { \
        $cmd = @('build', $proj, '--no-incremental', '-p:TreatWarningsAsErrors=true') + $forward; \
        if ($dryRun) { Write-Information "What if: dotnet $($cmd -join ' ')" -InformationAction Continue; continue }; \
        Write-Information "==> Lint $proj" -InformationAction Continue; \
        & dotnet @cmd; \
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } \
    }

# Clean build and publish artefacts (supports --dry-run)
clean *args:
    @$argv = @($args | Select-Object -Skip 1); \
    if ($argv -contains '--dry-run') { Write-Information 'What if: dotnet clean OssmSharp.slnx && Remove-Item .artifacts -Recurse -Force' -InformationAction Continue; exit 0 }; \
    Write-Information '==> Clean build artefacts' -InformationAction Continue; \
    & dotnet clean OssmSharp.slnx; \
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }; \
    if (Test-Path -LiteralPath '.artifacts') { Remove-Item -LiteralPath '.artifacts' -Recurse -Force }

# Run all repository test suites (supports --dry-run; use test-dotnet/test-js/test-ps for runner flags)
test *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $extra = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    if ($extra.Count -gt 0) { Write-Error "Runner-specific arguments ($($extra -join ' ')) are not supported on 'just test'. Pass them to 'just test-dotnet', 'just test-js', or 'just test-ps'."; exit 2 }; \
    foreach ($suite in @('test-dotnet', 'test-js', 'test-ps')) { \
        if ($dryRun) { & just $suite --dry-run } else { & just $suite }; \
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE } \
    }

# Run .NET xUnit v3 tests (supports --dry-run)
test-dotnet *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $forward = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    $cmd = @('test', '--solution', 'OssmSharp.slnx') + $forward; \
    if ($dryRun) { Write-Information "What if: dotnet $($cmd -join ' ')" -InformationAction Continue; exit 0 }; \
    Write-Information '==> Run .NET tests' -InformationAction Continue; \
    & dotnet @cmd; \
    exit $LASTEXITCODE

# Run browser JavaScript unit tests (supports --dry-run)
test-js *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $forward = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    $files = @(Get-ChildItem -LiteralPath 'tests/OssmSharp.Web.Tests/js' -Filter '*.test.mjs' | Sort-Object Name | ForEach-Object { $_.FullName }); \
    $cmd = @('--experimental-vm-modules', '--test') + $forward + $files; \
    if ($dryRun) { Write-Information "What if: node $($cmd -join ' ')" -InformationAction Continue; exit 0 }; \
    Write-Information '==> Run JavaScript tests' -InformationAction Continue; \
    & node @cmd; \
    exit $LASTEXITCODE

# Run PowerShell Pester tests (supports --dry-run, -Path <path>, -FullName <pattern>)
test-ps *args:
    @$argv = @($args | Select-Object -Skip 1); \
    $dryRun = $argv -contains '--dry-run'; \
    $rest = @($argv | Where-Object { $_ -ne '--dry-run' }); \
    $path = 'tests'; $fullName = $null; \
    for ($i = 0; $i -lt $rest.Count; $i++) { \
        if ($rest[$i] -in @('-Path', '--path') -and $i + 1 -lt $rest.Count) { $path = $rest[++$i] } \
        elseif ($rest[$i] -in @('-FullName', '--filter') -and $i + 1 -lt $rest.Count) { $fullName = $rest[++$i] } \
        else { Write-Error "Unsupported test-ps argument '$($rest[$i])'. Supported: --dry-run, -Path <path>, -FullName <pattern>."; exit 2 } \
    }; \
    if ($dryRun) { Write-Information "What if: Invoke-Pester -Path $path$(if ($fullName) { " -FullName $fullName" })" -InformationAction Continue; exit 0 }; \
    Write-Information '==> Run PowerShell tests' -InformationAction Continue; \
    $cfg = New-PesterConfiguration; \
    $cfg.Run.Path = $path; \
    if ($fullName) { $cfg.Filter.FullName = $fullName }; \
    $cfg.Run.PassThru = $true; \
    $result = Invoke-Pester -Configuration $cfg; \
    if ($result.FailedCount -ne 0 -or $result.PassedCount -eq 0) { exit 1 }
