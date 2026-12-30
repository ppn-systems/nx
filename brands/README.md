# Whitelabel Brands

Each subfolder under `brands/<slug>/` defines a client brand built with `-p:Brand=<slug>`.
Omitting `-p:Brand` (or passing `-p:Brand=nx`) builds the default **Nx** client.

## Adding a brand

1. Create `brands/<slug>/brand.json` and place `source/logo.svg` + `source/logo.png` (transparent RGBA).
   `portalColors` gives the admin portal the brand's colours: `light` and `dark`, each with `accent`, `accentHover`,
   `accentContrast`, `accentSoft`, `link`, `heroBg`, `heroMuted` and `heroActive` as `#RRGGBB`. Text on the hero colours is
   white. `tests/wasm/Nx.Web.Tests` checks the contrast of every pair.
2. Run `python scripts/generate-brand-assets.py` to generate:
   - `brands/<slug>/brand.props` (MSBuild properties)
   - `brands/<slug>/desktop/` (`logo.ico`, `logo.png`)
   - `brands/<slug>/android/` (`ic_launcher.png`, `ic_launcher_foreground.png`, `colors.xml`, `strings.xml`, `ic_stat_nx.xml`)
   - `brands/<slug>/ios/AppIcon.appiconset/`
   - `wasm/Nx.Web/wwwroot/brands/<domain>/` and `wasm/Nx.Web/wwwroot/js/brand.js` for multi-domain Web Admin Portal (`W1`)
   - `wasm/Nx.Web/wwwroot/css/brands.css` (the portal colours of every brand)
3. Build native targets with `-p:Brand=<slug>`:

```bash
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r win-x64 -p:Brand=<slug>
dotnet build app/Nx.Android/Nx.Android.csproj -c Release -p:PublishTrimmed=false -p:RunAOTCompilation=false -p:Brand=<slug>
```
