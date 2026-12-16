# Repository architecture

The repository ships three first-party projects and three matching test projects:

| Project | Role | Depends on |
| --- | --- | --- |
| [OssmSharp.Runtime.Oem](../src/OssmSharp.Runtime.Oem/OssmSharp.Runtime.Oem.csproj) | Bluetooth discovery, control lease, command encoding, and speed conversion for OSSM devices | `Shiny.BluetoothLE` |
| [OssmSharp.Cli](../src/OssmSharp.Cli/OssmSharp.Cli.csproj) | Interactive terminal prompt and device listing tool | `OssmSharp.Runtime.Oem` |
| [OssmSharp.Web](../src/OssmSharp.Web/OssmSharp.Web.csproj) | Single-process web host running two isolated loopback listeners: Admin (`127.0.0.1:5002`) and Guest (`127.0.0.1:5001`) | `OssmSharp.Runtime.Oem` |

## Web host isolation

[OssmSharp.Web](../src/OssmSharp.Web/Program.cs) creates one shared in-process
[ControlSession](../src/OssmSharp.Web/Control/ControlSession.cs) and exposes it to two separate
`WebApplication` instances inside the same process:

| Listener | Default address | Registered session contract | Routes |
| --- | --- | --- | --- |
| [AdminWebApplication](../src/OssmSharp.Web/Hosting/AdminWebApplication.cs) | `127.0.0.1:5002` | `IAdminControlSession` only | Explicit `RazorComponentResult<AdminApp>` routes (`/`, `/not-found`) |
| [GuestWebApplication](../src/OssmSharp.Web/Hosting/GuestWebApplication.cs) | `127.0.0.1:5001` | `IGuestControlSession` only | Guest session endpoints (`/guest-session/*`) and explicit `RazorComponentResult<GuestApp>` routes (`/`, `/join`, `/not-found`) |

The Admin listener has no authentication and stays loopback-only. Keeping two isolated
`WebApplication` routers and DI containers ensures a reverse-proxied Guest port cannot reach Admin
routes or `IAdminControlSession`.

## Runtime.Oem internals

[OssmDevice](../src/OssmSharp.Runtime.Oem/OssmDevice.cs) owns the connection, control lease,
response correlation, and motion-stream subscriptions. Its `io` gate serialises operations other
than Stop; `writes` serialises issued Bluetooth transfers without holding the gate while waiting for
a terminal response.

[MotionSettings](../src/OssmSharp.Runtime.Oem/MotionSettings.cs) performs basic range checks and
converts requested speed to raw velocity by the following equation:

`rawVelocity = floor(speedPercent * strokePercent / 100)`

For example, 53% speed at 10% stroke produces 5% raw velocity. This reduces acceleration over short
distances.

[DeviceState](../src/OssmSharp.Runtime.Oem/DeviceState.cs) parses snapshots with `Utf8JsonReader`
and calculates current speed from velocity and stroke in the same snapshot. The firmware controls
motion and decides whether it is safe.

Key supporting types in `OssmSharp.Runtime.Oem`:

| Area | Types and role |
| --- | --- |
| Discovery | [DeviceDiscovery](../src/OssmSharp.Runtime.Oem/DeviceDiscovery.cs), [IDeviceDiscovery](../src/OssmSharp.Runtime.Oem/IDeviceDiscovery.cs), and [DiscoveredDevice](../src/OssmSharp.Runtime.Oem/DiscoveredDevice.cs), using `Shiny.BluetoothLE` to scan for devices. |
| Contracts | [IOssmDevice](../src/OssmSharp.Runtime.Oem/IOssmDevice.cs), [SetResult](../src/OssmSharp.Runtime.Oem/SetResult.cs), [SetStatus](../src/OssmSharp.Runtime.Oem/SetStatus.cs), [DeviceWriteException](../src/OssmSharp.Runtime.Oem/DeviceWriteException.cs), and [OssmDeviceOptions](../src/OssmSharp.Runtime.Oem/OssmDeviceOptions.cs). |
| Protocol | [Request](../src/OssmSharp.Runtime.Oem/Request.cs), [FirmwareCommand](../src/OssmSharp.Runtime.Oem/Protocol/FirmwareCommand.cs), [BleLifecycleDelegate](../src/OssmSharp.Runtime.Oem/Protocol/BleLifecycleDelegate.cs), and [RadJsonContext](../src/OssmSharp.Runtime.Oem/Protocol/RadJsonContext.cs). |
