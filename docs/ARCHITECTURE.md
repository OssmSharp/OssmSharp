# Repository architecture

This document covers the architecture of the `OssmSharp` repository: the device library
(`OssmSharp.Runtime.Oem`), the terminal tool (`OssmSharp.Cli`), and the single-process local web
host (`OssmSharp.Web`). Diagrams are generated from
[docs/architecture/workspace.dsl](architecture/workspace.dsl) with Structurizr DSL.

## System context

![System context diagram](architecture/diagrams/SystemContext.svg)

A local user controls an OSSM device through the loopback Admin web UI or the CLI. An optional
remote guest connects through a user-managed HTTPS reverse proxy (such as Tailscale, ngrok, or
Cloudflare Tunnel) running on the same computer and forwarding only to the Guest listener on
`127.0.0.1:5001`.

## Containers

![Container diagram](architecture/diagrams/Containers.svg)

The repository ships three first-party projects and three matching test projects:

| Project | Role | Depends on |
| --- | --- | --- |
| [OssmSharp.Runtime.Oem](../src/OssmSharp.Runtime.Oem/OssmSharp.Runtime.Oem.csproj) | Bluetooth discovery, control lease, command encoding, speed conversion, and shared `OssmSharp.Runtime` contracts | `Shiny.BluetoothLE` |
| [OssmSharp.Cli](../src/OssmSharp.Cli/OssmSharp.Cli.csproj) | Interactive terminal prompt and device listing tool | `OssmSharp.Runtime.Oem` |
| [OssmSharp.Web](../src/OssmSharp.Web/OssmSharp.Web.csproj) | Single-process web host running two isolated loopback listeners: Admin (`127.0.0.1:5002`) and Guest (`127.0.0.1:5001`) | `OssmSharp.Runtime.Oem` |

## Web host isolation

![Web host component diagram](architecture/diagrams/WebComponents.svg)

[Program.cs](../src/OssmSharp.Web/Program.cs) creates one shared in-process
[ControlSession](../src/OssmSharp.Web/Control/ControlSession.cs) and exposes it through separate
role interfaces to two independent `WebApplication` instances inside the same OS process:

| Listener | Default address | Registered session contract | Routes |
| --- | --- | --- | --- |
| [AdminWebApplication](../src/OssmSharp.Web/Hosting/AdminWebApplication.cs) | `127.0.0.1:5002` | `IAdminControlSession` only | Explicit `RazorComponentResult<AdminApp>` route (`/`) |
| [GuestWebApplication](../src/OssmSharp.Web/Hosting/GuestWebApplication.cs) | `127.0.0.1:5001` | `IGuestControlSession` only | Guest session endpoints (`/guest-session/*`) and explicit `RazorComponentResult<GuestApp>` routes (`/`, `/join`, `/not-found`, fallback 404) |

The Admin listener has no authentication and stays loopback-only. Keeping two isolated
`WebApplication` routers and DI containers ensures a reverse-proxied Guest port cannot reach Admin
routes or `IAdminControlSession`. [DeviceLeaseManagementService](../src/OssmSharp.Web/Control/DeviceLeaseManagementService.cs)
ticks every 100 ms to expire fixed 24-hour guest sessions and retry any required Stop.

## Runtime.Oem internals

For full protocol, arming, lease, and Bluetooth details, see
[src/OssmSharp.Runtime.Oem/README.md](../src/OssmSharp.Runtime.Oem/README.md).

[OssmDevice](../src/OssmSharp.Runtime.Oem/OssmDevice.cs) owns the connection, control lease,
response matching, and motion stream. Its `io` gate serialises operations except Stop. The `writes`
gate serialises Bluetooth transfers and releases before waiting for a terminal response.

[MotionSettings](../src/OssmSharp.Runtime.Oem/MotionSettings.cs) validates basic ranges (0–100),
not pattern-specific rules, and converts speed to raw velocity:

```text
rawVelocity = floor(speedPercent * strokePercent / 100)
```

At 10% stroke, 53% speed sends 5% raw velocity. Zero speed, zero stroke, or a result below 1% sends
zero. Depth and sensation do not affect the conversion.

[DeviceState](../src/OssmSharp.Runtime.Oem/DeviceState.cs) parses snapshots with `Utf8JsonReader`
and calculates current speed as `100 * velocity / stroke` from one snapshot. It preserves decimals
and values above 100%; zero stroke gives unknown speed (`null`). Consumers use `Speed` without
converting it. These percentages are not physical speed or strokes per minute. The firmware
controls motion and decides whether it is safe.

Key supporting types in `OssmSharp.Runtime.Oem`:

| Area | Types and role |
| --- | --- |
| Discovery | [DeviceDiscovery](../src/OssmSharp.Runtime.Oem/DeviceDiscovery.cs), [IDeviceDiscovery](../src/OssmSharp.Runtime.Oem/IDeviceDiscovery.cs), and [DiscoveredDevice](../src/OssmSharp.Runtime.Oem/DiscoveredDevice.cs), using `Shiny.BluetoothLE` to scan for devices. |
| Contracts (`OssmSharp.Runtime` & `OssmSharp.Runtime.Oem`) | [IOssmDevice](../src/OssmSharp.Runtime.Oem/IOssmDevice.cs), [SetResult](../src/OssmSharp.Runtime.Oem/SetResult.cs), [SetStatus](../src/OssmSharp.Runtime.Oem/SetStatus.cs), [DeviceWriteException](../src/OssmSharp.Runtime.Oem/DeviceWriteException.cs), and [OssmDeviceOptions](../src/OssmSharp.Runtime.Oem/OssmDeviceOptions.cs). |
| Protocol | [Request](../src/OssmSharp.Runtime.Oem/Request.cs), [FirmwareCommand](../src/OssmSharp.Runtime.Oem/Protocol/FirmwareCommand.cs), [BleLifecycleDelegate](../src/OssmSharp.Runtime.Oem/Protocol/BleLifecycleDelegate.cs), and [RadJsonContext](../src/OssmSharp.Runtime.Oem/Protocol/RadJsonContext.cs). |
