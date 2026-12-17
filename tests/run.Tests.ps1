BeforeAll {
    $scriptPath = Join-Path $PSScriptRoot '../run.ps1'
}

Describe 'run.ps1' {
    It 'supports a side-effect-free preview with its documented defaults' {
        { & $scriptPath -WhatIf } | Should -Not -Throw
    }

    It 'rejects duplicate listener ports before starting the host' {
        { & $scriptPath -AdminPort 5001 -GuestPort 5001 -WhatIf } |
            Should -Throw -ExpectedMessage '*must use different ports*'
    }

    It 'emits the dotnet run -e command under -Verbose without starting when -WhatIf is set' {
        $verbose = & $scriptPath -AdminPort 5102 -GuestPort 5101 -DeviceIdentifier 'dev-1' -WhatIf -Verbose 4>&1
        $text = ($verbose | Out-String)

        $text | Should -Match 'OSSM__Web__AdminPort=5102'
        $text | Should -Match 'OSSM__Web__GuestPort=5101'
        $text | Should -Match 'OSSM__Control__DeviceIdentifier=dev-1'
        $text | Should -Not -Match 'ApiPort'
    }
}
