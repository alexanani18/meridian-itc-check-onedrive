# Build tools downloaded inside the build sandbox. Every file is verified against the pinned hash before use.
# Sources: official Microsoft release metadata, the PowerShell GitHub release digest, the winget manifest for Inno Setup.
# To update a tool: change Url and Hash together, from the publisher's official metadata only.
@{
    PowerShell = @{
        Version   = '7.7.0'
        Url       = 'https://github.com/PowerShell/PowerShell/releases/download/v7.7.0/PowerShell-7.7.0-win-x64.zip'
        Algorithm = 'SHA256'
        Hash      = '7c74e03b20a75b59715847439d046a6214b1863ee79b187872980f139bb4a05f'
    }
    DotnetSdk = @{
        Version   = '10.0.404'
        Url       = 'https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip'
        Algorithm = 'SHA512'
        Hash      = '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
    }
    InnoSetup = @{
        Version   = '6.7.3'
        Url       = 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_3/innosetup-6.7.3.exe'
        Algorithm = 'SHA256'
        Hash      = '9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732'
    }
}
