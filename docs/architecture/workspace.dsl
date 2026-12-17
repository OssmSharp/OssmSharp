workspace "OssmSharp" "C4 architecture for the OssmSharp device library, CLI, and single-process web host." {

    !identifiers hierarchical

    model {
        user = person "User" "Controls an OSSM device locally and manages guest access."
        guest = person "Guest" "Adjusts motion settings from a remote browser using a single-use invitation."

        ossmDevice = softwareSystem "OSSM Device" "Hardware device running RAD BLE v1 firmware; controls physical motion and safety." {
            tags "External"
        }
        reverseProxy = softwareSystem "HTTPS Reverse Proxy" "User-managed HTTPS tunnel or proxy (Tailscale, ngrok, Cloudflare Tunnel) on the same computer." {
            tags "External"
        }

        ossmSharp = softwareSystem "OssmSharp" "Bluetooth discovery, motion control library, terminal tool, and local web host for OSSM devices." {
            cli = container "OssmSharp.Cli" "Interactive terminal prompt and device listing tool." ".NET 11 Console App"
            webHost = container "OssmSharp.Web" "Single-process web host running two isolated loopback listeners sharing one in-process session." ".NET 11 ASP.NET Core / Blazor Server" {
                adminListener = component "Admin Web Application" "Loopback-only unauthenticated user UI on 127.0.0.1:5002 (Home.razor, '/' route)." "WebApplication / Blazor Server"
                guestListener = component "Guest Web Application" "Guest UI and cookie session endpoints on 127.0.0.1:5001 ('/', '/join', '/not-found', '/guest-session/*')." "WebApplication / Blazor Server"
                controlSession = component "Control Session" "In-process session owning invitations, guest admission, Stop-priority handling, and device ownership." "C# Service (IAdminControlSession, IGuestControlSession)"
                leaseService = component "Device Lease Management Service" "Background timer expiring fixed 24h guest sessions and retrying required Stops." "BackgroundService"
            }
            runtimeLib = container "OssmSharp.Runtime.Oem" "NuGet library providing Bluetooth discovery, RAD BLE v1 protocol, control lease, and speed conversion (including OssmSharp.Runtime contracts)." ".NET 11 Class Library"
        }

        guest -> reverseProxy "Opens invitation link and adjusts settings" "HTTPS / WSS"
        user -> ossmSharp.webHost.adminListener "Connects device, invites guest, stops motion" "HTTP / WS (127.0.0.1:5002)"
        user -> ossmSharp.cli "Runs list and prompt commands" "Terminal"
        reverseProxy -> ossmSharp.webHost.guestListener "Forwards guest requests with Host, Origin, and X-Forwarded-Proto" "HTTP / WS (127.0.0.1:5001)"

        ossmSharp.cli -> ossmSharp.runtimeLib "Uses discovery and device APIs" "In-process (.NET)"
        ossmSharp.runtimeLib -> ossmDevice "Scans, writes RAD v1 commands, subscribes to motion stream" "Bluetooth LE"

        ossmSharp.webHost.adminListener -> ossmSharp.webHost.controlSession "Calls admin operations only" "IAdminControlSession"
        ossmSharp.webHost.guestListener -> ossmSharp.webHost.controlSession "Redeems invitation, joins, submits settings, stops" "IGuestControlSession"
        ossmSharp.webHost.leaseService -> ossmSharp.webHost.controlSession "Expires guest sessions and retries required Stops" "In-process (100 ms tick)"
        ossmSharp.webHost.controlSession -> ossmSharp.runtimeLib "Connects, applies settings, triggers Stop" "IOssmDevice / IDeviceDiscovery"
    }

    views {
        systemContext ossmSharp "SystemContext" "System context for OssmSharp, its users, reverse proxy, and OSSM hardware." {
            include *
            include guest
            autoLayout lr
        }

        container ossmSharp "Containers" "Runnable applications and shared runtime library inside OssmSharp." {
            include *
            include guest
            autoLayout lr
        }

        component ossmSharp.webHost "WebComponents" "Isolated Admin and Guest listeners sharing one in-process ControlSession inside OssmSharp.Web." {
            include *
            autoLayout lr
        }

        styles {
            element "Person" {
                shape Person
                background "#08427b"
                color "#ffffff"
            }
            element "Software System" {
                background "#1168bd"
                color "#ffffff"
            }
            element "External" {
                background "#6b7280"
                color "#ffffff"
            }
            element "Container" {
                background "#2b78c5"
                color "#ffffff"
            }
            element "Component" {
                background "#85bbf0"
                color "#000000"
            }
        }
    }
}
