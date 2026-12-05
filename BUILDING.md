# Building Snow

Requirements: .NET 10 SDK.

```bash
dotnet restore Snow.csproj
dotnet build Snow.csproj --configuration Release --no-restore
```

The compiled plugin is placed in `bin/Release/addons/counterstrikesharp/plugins/Snow/`.
