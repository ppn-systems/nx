# Whitelabel Brands

Each subfolder under `brands/<slug>/` defines a client brand built with `-p:Brand=<slug>`.
Omitting `-p:Brand` (or passing `-p:Brand=nx`) builds the default **Nx** client.

## Adding a brand

1. Create `brands/<slug>/brand.json` and place `source/logo.svg` + `source/logo.png` (transparent RGBA).
2. Run `python scripts/generate-brand-assets.py` to generate:
   - `brands/<slug>/brand.props` (MSBuild properties)
   - `brands/<slug>/desktop/` (`logo.ico`, `logo.png`)
   - `brands/<slug>/android/` (`ic_launcher.png`, `ic_launcher_foreground.png`, `colors.xml`, `strings.xml`, `ic_stat_nx.xml`)
   - `brands/<slug>/ios/AppIcon.appiconset/`
   - `wasm/Nx.Web/wwwroot/brands/<domain>/` and `wasm/Nx.Web/wwwroot/js/brand.js` for multi-domain Web Admin Portal (`W1`)
3. Build native targets with `-p:Brand=<slug>`:

```bash
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r win-x64 -p:Brand=<slug>
dotnet build app/Nx.Android/Nx.Android.csproj -c Release -p:PublishTrimmed=false -p:RunAOTCompilation=false -p:Brand=<slug>
```
