#!/usr/bin/env python3
"""Generate native (Desktop, Android, iOS) and Web Admin Portal brand assets from brands/<slug>/brand.json."""

from __future__ import annotations

import io
import json
import re
import shutil
import struct
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Any

from PIL import Image, ImageDraw

REPO_ROOT = Path(__file__).resolve().parent.parent
BRANDS_DIR = REPO_ROOT / "brands"
WASM_WWWROOT = REPO_ROOT / "wasm" / "Nx.Web" / "wwwroot"
WASM_BRANDS_DIR = WASM_WWWROOT / "brands"
WASM_BRAND_JS = WASM_WWWROOT / "js" / "brand.js"
WASM_BRAND_CSS = WASM_WWWROOT / "css" / "brands.css"
DEFAULT_DESKTOP_LOGO_PNG = REPO_ROOT / "docs" / "assets" / "logo.png"

HEX_COLOR_RE = re.compile(r"^#[0-9a-fA-F]{6}$")
SLUG_RE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
ASSEMBLY_RE = re.compile(r"^[A-Za-z][A-Za-z0-9_.]*$")
APP_ID_RE = re.compile(r"^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$")
MATRIX_RE = re.compile(
    r"matrix\(\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*\)"
)

IOS_ICON_SPECS: list[tuple[str, str, str, str, int]] = [
    ("iphone", "20x20", "2x", "icon-20@2x.png", 40),
    ("iphone", "20x20", "3x", "icon-20@3x.png", 60),
    ("iphone", "29x29", "2x", "icon-29@2x.png", 58),
    ("iphone", "29x29", "3x", "icon-29@3x.png", 87),
    ("iphone", "40x40", "2x", "icon-40@2x.png", 80),
    ("iphone", "40x40", "3x", "icon-40@3x.png", 120),
    ("iphone", "60x60", "2x", "icon-60@2x.png", 120),
    ("iphone", "60x60", "3x", "icon-60@3x.png", 180),
    ("ipad", "76x76", "2x", "icon-76@2x.png", 152),
    ("ipad", "83.5x83.5", "2x", "icon-83.5@2x.png", 167),
    ("ios-marketing", "1024x1024", "1x", "icon-1024.png", 1024),
]


# The portal's tokens a brand sets, in the order brands.css writes them: brand.json name, CSS custom property.
PORTAL_COLORS: list[tuple[str, str]] = [
    ("accent", "--accent"),
    ("accentHover", "--accent-hover"),
    ("accentContrast", "--accent-contrast"),
    ("accentSoft", "--accent-soft"),
    ("link", "--link"),
    ("heroBg", "--hero-bg"),
    ("heroMuted", "--hero-muted"),
    ("heroActive", "--hero-active"),
]


def hex_to_rgb(hex_color: str) -> tuple[int, int, int]:
    value = hex_color.lstrip("#")
    return (int(value[0:2], 16), int(value[2:4], 16), int(value[4:6], 16))


def is_light_color(rgb: tuple[int, int, int]) -> bool:
    luminance = (0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2]) / 255.0
    return luminance > 0.75


def xml_escape(value: str) -> str:
    return (
        value.replace("&", "&amp;")
        .replace("<", "&lt;")
        .replace(">", "&gt;")
        .replace('"', "&quot;")
        .replace("'", "&apos;")
    )


def trim_glyph(image: Image.Image) -> Image.Image:
    rgba = image.convert("RGBA")
    bbox = rgba.getbbox()
    return rgba.crop(bbox) if bbox else rgba


def fit_glyph(glyph: Image.Image, max_size: int) -> Image.Image:
    w, h = glyph.size
    if w <= 0 or h <= 0:
        return glyph.resize((max_size, max_size), Image.Resampling.LANCZOS)
    scale = min(max_size / w, max_size / h)
    new_w = max(1, round(w * scale))
    new_h = max(1, round(h * scale))
    return glyph.resize((new_w, new_h), Image.Resampling.LANCZOS)


def render_square_tile(
    glyph: Image.Image,
    size: int,
    glyph_ratio: float,
    tile_rgb: tuple[int, int, int] | None,
    opaque: bool,
    rounded: bool = False,
) -> Image.Image:
    if rounded:
        scale = 4
        hi_size = size * scale
        canvas = Image.new("RGBA", (hi_size, hi_size), (0, 0, 0, 0))
        draw = ImageDraw.Draw(canvas)
        radius = round(hi_size * 0.22)
        fill = (*tile_rgb, 255) if tile_rgb else (255, 255, 255, 255)
        outline = (208, 215, 213, 255) if tile_rgb and is_light_color(tile_rgb) else None
        stroke = max(scale, round(hi_size * 0.015)) if outline else 0
        draw.rounded_rectangle(
            [0, 0, hi_size - 1, hi_size - 1],
            radius=radius,
            fill=fill,
            outline=outline,
            width=stroke,
        )
        canvas = canvas.resize((size, size), Image.Resampling.LANCZOS)
    else:
        bg = (*tile_rgb, 255) if tile_rgb else (0, 0, 0, 0)
        canvas = Image.new("RGBA", (size, size), bg)

    target_glyph = max(1, round(size * glyph_ratio))
    fitted = fit_glyph(glyph, target_glyph)
    offset = ((size - fitted.width) // 2, (size - fitted.height) // 2)
    canvas.alpha_composite(fitted, offset)
    return canvas.convert("RGB") if opaque else canvas


def save_png(image: Image.Image, path: Path, max_bytes: int | None = None) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    buf = io.BytesIO()
    image.save(buf, format="PNG", optimize=True, compress_level=9)
    data = buf.getvalue()
    if max_bytes is not None and len(data) >= max_bytes:
        for colors in (256, 128, 64):
            quantized = image.quantize(colors=colors, method=Image.Quantize.FASTOCTREE, dither=Image.Dither.NONE)
            q_buf = io.BytesIO()
            quantized.save(q_buf, format="PNG", optimize=True, compress_level=9)
            if len(q_buf.getvalue()) < max_bytes:
                data = q_buf.getvalue()
                break
        if len(data) >= max_bytes:
            raise ValueError(f"{path} is {len(data)} bytes, exceeding limit of {max_bytes} bytes")
    path.write_bytes(data)


def write_ico(path: Path, frames: list[Image.Image]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    encoded_frames: list[tuple[int, int, bytes]] = []
    for frame in frames:
        rgba = frame.convert("RGBA")
        buf = io.BytesIO()
        rgba.save(buf, format="PNG", optimize=True, compress_level=9)
        encoded_frames.append((rgba.width, rgba.height, buf.getvalue()))

    header = struct.pack("<HHH", 0, 1, len(encoded_frames))
    offset = 6 + 16 * len(encoded_frames)
    entries = bytearray()
    payload = bytearray()
    for width, height, png_bytes in encoded_frames:
        w_byte = 0 if width >= 256 else width
        h_byte = 0 if height >= 256 else height
        entries.extend(struct.pack("<BBBBHHII", w_byte, h_byte, 0, 0, 1, 32, len(png_bytes), offset))
        payload.extend(png_bytes)
        offset += len(png_bytes)

    path.write_bytes(header + bytes(entries) + bytes(payload))


def generate_ios_iconset(glyph: Image.Image, tile_rgb: tuple[int, int, int] | None, out_dir: Path, glyph_ratio: float) -> None:
    out_dir.mkdir(parents=True, exist_ok=True)
    images_meta: list[dict[str, str]] = []
    for idiom, pt_size, scale, filename, px in IOS_ICON_SPECS:
        img = render_square_tile(glyph, px, glyph_ratio=glyph_ratio, tile_rgb=tile_rgb, opaque=True, rounded=False)
        save_png(img, out_dir / filename)
        images_meta.append(
            {
                "idiom": idiom,
                "size": pt_size,
                "scale": scale,
                "filename": filename,
            }
        )

    contents = {
        "images": images_meta,
        "info": {"version": 1, "author": "xcode"},
    }
    (out_dir / "Contents.json").write_text(json.dumps(contents, indent=2) + "\n", encoding="utf-8")


def generate_default_nx_ios_icons() -> None:
    if not DEFAULT_DESKTOP_LOGO_PNG.exists():
        raise FileNotFoundError(f"Missing default Nx logo: {DEFAULT_DESKTOP_LOGO_PNG}")
    with Image.open(DEFAULT_DESKTOP_LOGO_PNG) as raw:
        rgb = raw.convert("RGB")
        out_dir = BRANDS_DIR / "nx" / "ios" / "AppIcon.appiconset"
        out_dir.mkdir(parents=True, exist_ok=True)
        images_meta: list[dict[str, str]] = []
        for idiom, pt_size, scale, filename, px in IOS_ICON_SPECS:
            resized = rgb.resize((px, px), Image.Resampling.LANCZOS)
            save_png(resized, out_dir / filename)
            images_meta.append(
                {
                    "idiom": idiom,
                    "size": pt_size,
                    "scale": scale,
                    "filename": filename,
                }
            )
        contents = {"images": images_meta, "info": {"version": 1, "author": "xcode"}}
        (out_dir / "Contents.json").write_text(json.dumps(contents, indent=2) + "\n", encoding="utf-8")


def svg_to_android_vector(svg_path: Path, out_path: Path) -> None:
    tree = ET.parse(svg_path)
    root = tree.getroot()
    view_box_raw = root.attrib.get("viewBox", "0 0 24 24").split()
    vb_min_x, vb_min_y, vb_w, vb_h = (float(v) for v in view_box_raw[:4])
    pad = max(vb_w, vb_h) * 0.10
    viewport = max(vb_w, vb_h) + 2.0 * pad
    shift_x = -vb_min_x + (viewport - vb_w) / 2.0
    shift_y = -vb_min_y + (viewport - vb_h) / 2.0

    lines = [
        '<?xml version="1.0" encoding="utf-8"?>',
        '<vector xmlns:android="http://schemas.android.com/apk/res/android"',
        '    android:width="24dp"',
        '    android:height="24dp"',
        f'    android:viewportWidth="{viewport:.4f}"',
        f'    android:viewportHeight="{viewport:.4f}">',
        f'    <group android:translateX="{shift_x:.4f}" android:translateY="{shift_y:.4f}">',
    ]

    for elem in root.iter():
        if not elem.tag.endswith("path"):
            continue
        d = elem.attrib.get("d", "").strip()
        if not d:
            continue
        transform = elem.attrib.get("transform", "").strip()
        match = MATRIX_RE.match(transform)
        if match:
            a, b, c, d_coef, tx, ty = (float(match.group(i)) for i in range(1, 7))
            if b != 0.0 or c != 0.0:
                raise ValueError(f"Unsupported non-axis transform in {svg_path}: {transform}")
            lines.append(
                f'        <group android:translateX="{tx:.4f}" android:translateY="{ty:.4f}" android:scaleX="{a:.4f}" android:scaleY="{d_coef:.4f}">'
            )
            lines.append(f'            <path android:fillColor="#FFFFFFFF" android:pathData="{xml_escape(d)}" />')
            lines.append("        </group>")
        else:
            lines.append(f'        <path android:fillColor="#FFFFFFFF" android:pathData="{xml_escape(d)}" />')

    lines.append("    </group>")
    lines.append("</vector>")
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def validate_brand(brand: dict[str, Any], folder_name: str) -> None:
    slug = brand.get("slug", "")
    if slug != folder_name or not SLUG_RE.match(slug) or slug == "nx":
        raise ValueError(f"Invalid brand slug '{slug}' in folder '{folder_name}'")

    short_name = brand.get("shortName", "")
    if not short_name or len(short_name) > 32:
        raise ValueError(f"{slug}: shortName must be 1..32 characters")

    for field in ("displayName", "workspaceTitle", "adminTitleVi", "adminTitleEn", "storageCompany", "storageProduct"):
        if not str(brand.get(field, "")).strip():
            raise ValueError(f"{slug}: missing '{field}'")

    if not ASSEMBLY_RE.match(brand.get("assemblyName", "")):
        raise ValueError(f"{slug}: assemblyName must be a valid ASCII identifier")

    if not APP_ID_RE.match(brand.get("applicationId", "")):
        raise ValueError(f"{slug}: applicationId must be reverse-DNS lowercase")

    for color_key in ("themeColor", "tileColor"):
        if not HEX_COLOR_RE.match(brand.get(color_key, "")):
            raise ValueError(f"{slug}: {color_key} must be #RRGGBB")

    portal = brand.get("portalColors")
    if not isinstance(portal, dict) or set(portal) != {"light", "dark"}:
        raise ValueError(f"{slug}: portalColors must have exactly 'light' and 'dark'")
    names = {name for name, _ in PORTAL_COLORS}
    for scheme, colors in portal.items():
        if not isinstance(colors, dict) or set(colors) != names:
            raise ValueError(f"{slug}: portalColors.{scheme} must have exactly {', '.join(sorted(names))}")
        for name, color in colors.items():
            if not HEX_COLOR_RE.match(str(color)):
                raise ValueError(f"{slug}: portalColors.{scheme}.{name} must be #RRGGBB")


def write_brand_props(brand: dict[str, Any], out_path: Path) -> None:
    app_id = brand["applicationId"]
    company = brand["storageCompany"]
    product = brand["storageProduct"]
    props = [
        "<Project>",
        "    <PropertyGroup>",
        f"        <BrandSlug>{xml_escape(brand['slug'])}</BrandSlug>",
        f"        <BrandDisplayName>{xml_escape(brand['displayName'])}</BrandDisplayName>",
        f"        <BrandShortName>{xml_escape(brand['shortName'])}</BrandShortName>",
        f"        <BrandWorkspaceTitle>{xml_escape(brand['workspaceTitle'])}</BrandWorkspaceTitle>",
        f"        <BrandAssemblyName>{xml_escape(brand['assemblyName'])}</BrandAssemblyName>",
        f"        <BrandApplicationId>{xml_escape(app_id)}</BrandApplicationId>",
        f"        <BrandStorageCompany>{xml_escape(company)}</BrandStorageCompany>",
        f"        <BrandStorageProduct>{xml_escape(product)}</BrandStorageProduct>",
        f"        <BrandStartupWindowsFile>{xml_escape(company)}.{xml_escape(product)}.cmd</BrandStartupWindowsFile>",
        f"        <BrandStartupMacLabel>{xml_escape(app_id)}</BrandStartupMacLabel>",
        f"        <BrandStartupLinuxFile>{xml_escape(app_id)}.desktop</BrandStartupLinuxFile>",
        f"        <BrandThemeColor>{xml_escape(brand['themeColor'])}</BrandThemeColor>",
        f"        <BrandTileColor>{xml_escape(brand['tileColor'])}</BrandTileColor>",
        f"        <BrandDefaultServerHost>{xml_escape(brand.get('defaultServerHost', ''))}</BrandDefaultServerHost>",
        f"        <BrandDefaultOrganizationSlug>{xml_escape(brand.get('defaultOrganizationSlug', ''))}</BrandDefaultOrganizationSlug>",
        f"        <BrandReleaseBaseUrl>{xml_escape(brand.get('releaseBaseUrl', 'https://github.com/ppn-systems/nx/releases/latest/download'))}</BrandReleaseBaseUrl>",
        f"        <BrandReleasePublicKeySpkiBase64>{xml_escape(brand.get('releasePublicKeySpkiBase64', ''))}</BrandReleasePublicKeySpkiBase64>",
        "    </PropertyGroup>",
        "</Project>",
    ]
    out_path.write_text("\n".join(props) + "\n", encoding="utf-8")


def generate_web_domain(
    brand: dict[str, Any],
    domain: str,
    glyph: Image.Image,
    svg_path: Path,
    tile_rgb: tuple[int, int, int],
) -> None:
    out_dir = WASM_BRANDS_DIR / domain
    out_dir.mkdir(parents=True, exist_ok=True)

    domain_brand = {
        "name": brand["displayName"],
        "shortName": brand["shortName"],
        "adminTitleVi": brand["adminTitleVi"],
        "adminTitleEn": brand["adminTitleEn"],
        "themeColor": brand["themeColor"],
        "tileColor": brand["tileColor"],
        "defaultServerHost": brand.get("defaultServerHost", ""),
        "defaultOrganizationSlug": brand.get("defaultOrganizationSlug", ""),
    }
    (out_dir / "brand.json").write_text(json.dumps(domain_brand, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

    manifest = {
        "name": brand["adminTitleVi"],
        "short_name": brand["shortName"],
        "description": brand["adminTitleVi"],
        "lang": "vi",
        "start_url": "/",
        "scope": "/",
        "display": "standalone",
        "theme_color": brand["themeColor"],
        "background_color": brand["tileColor"],
        "icons": [
            {"src": f"/brands/{domain}/logo.svg", "sizes": "any", "type": "image/svg+xml", "purpose": "any"},
            {"src": f"/brands/{domain}/icon-192.png", "sizes": "192x192", "type": "image/png", "purpose": "any"},
            {"src": f"/brands/{domain}/icon-512.png", "sizes": "512x512", "type": "image/png", "purpose": "any"},
            {"src": f"/brands/{domain}/icon-maskable-512.png", "sizes": "512x512", "type": "image/png", "purpose": "maskable"},
            {"src": f"/brands/{domain}/favicon.ico", "sizes": "16x16 32x32 48x48", "type": "image/x-icon"},
        ],
    }
    (out_dir / "manifest.webmanifest").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

    shutil.copyfile(svg_path, out_dir / "logo.svg")

    max_png_bytes = 40 * 1024
    save_png(render_square_tile(glyph, 256, 0.76, None, opaque=False), out_dir / "logo.png", max_bytes=max_png_bytes)

    fav16 = render_square_tile(glyph, 16, 0.78, tile_rgb, opaque=False, rounded=True)
    fav32 = render_square_tile(glyph, 32, 0.76, tile_rgb, opaque=False, rounded=True)
    fav48 = render_square_tile(glyph, 48, 0.76, tile_rgb, opaque=False, rounded=True)
    save_png(fav16, out_dir / "favicon-16.png", max_bytes=max_png_bytes)
    save_png(fav32, out_dir / "favicon-32.png", max_bytes=max_png_bytes)
    write_ico(out_dir / "favicon.ico", [fav16, fav32, fav48])

    save_png(render_square_tile(glyph, 180, 0.68, tile_rgb, opaque=True), out_dir / "apple-touch-icon.png", max_bytes=max_png_bytes)
    save_png(render_square_tile(glyph, 192, 0.74, tile_rgb, opaque=True), out_dir / "icon-192.png", max_bytes=max_png_bytes)
    save_png(render_square_tile(glyph, 512, 0.74, tile_rgb, opaque=True), out_dir / "icon-512.png", max_bytes=max_png_bytes)
    save_png(render_square_tile(glyph, 512, 0.60, tile_rgb, opaque=True), out_dir / "icon-maskable-512.png", max_bytes=max_png_bytes)


def write_brand_css(portal_brands: list[tuple[str, dict[str, dict[str, str]]]]) -> None:
    def rule(selector: str, colors: dict[str, str], indent: str) -> str:
        lines = [f"{indent}{selector} {{"]
        lines.extend(f"{indent}    {token}: {colors[name]};" for name, token in PORTAL_COLORS)
        lines.append(f"{indent}}}")
        return "\n".join(lines)

    blocks = [
        "/* Generated by scripts/generate-brand-assets.py from brands/<slug>/brand.json (portalColors). The nx colours are\n"
        "   those of tokens.css; js/brand.js names the brand of the address in <html data-brand>. */"
    ]
    for slug, portal in portal_brands:
        root = f':root[data-brand="{slug}"]'
        blocks.append(rule(root, portal["light"], ""))
        system = rule(f'{root}:not([data-theme="light"])', portal["dark"], "    ")
        blocks.append("@media (prefers-color-scheme: dark) {\n" + system + "\n}")
        blocks.append(rule(f'{root}[data-theme="dark"]', portal["dark"], ""))
    WASM_BRAND_CSS.parent.mkdir(parents=True, exist_ok=True)
    WASM_BRAND_CSS.write_text("\n\n".join(blocks) + "\n", encoding="utf-8")


def write_brand_js(web_brands: dict[str, dict[str, str]]) -> None:
    brands_json = json.dumps(web_brands, indent=4, ensure_ascii=False, sort_keys=True)
    script = f"""// Generated by scripts/generate-brand-assets.py. Resolves custom-domain branding synchronously before first paint.
(function () {{
    'use strict';

    var LANG_KEY = 'nx.admin.lang';
    var BRANDS = {brands_json};

    function resolveDomain(hostname) {{
        var host = String(hostname || '').trim().toLowerCase();
        while (host.length > 0) {{
            if (Object.prototype.hasOwnProperty.call(BRANDS, host)) {{
                return host;
            }}
            var dot = host.indexOf('.');
            if (dot < 0) {{
                break;
            }}
            host = host.slice(dot + 1);
        }}
        return '';
    }}

    function currentLanguage() {{
        try {{
            var stored = window.localStorage.getItem(LANG_KEY);
            if (stored === 'vi' || stored === 'en') {{
                return stored;
            }}
        }} catch (e) {{ /* storage blocked */ }}
        return (navigator.language || '').toLowerCase().indexOf('vi') === 0 ? 'vi' : 'en';
    }}

    var domain = resolveDomain(window.location.hostname);
    var brand = domain ? BRANDS[domain] : null;
    var lang = currentLanguage();

    var manifest = document.createElement('link');
    manifest.setAttribute('rel', 'manifest');
    manifest.setAttribute('href', brand ? 'brands/' + domain + '/manifest.webmanifest' : 'manifest.webmanifest');
    document.head.appendChild(manifest);

    if (brand) {{
        var base = 'brands/' + domain + '/';
        document.title = lang === 'en' ? brand.adminTitleEn : brand.adminTitleVi;

        var ico = document.getElementById('nx-icon-ico');
        if (ico) {{ ico.setAttribute('href', base + 'favicon.ico'); }}
        var icon32 = document.getElementById('nx-icon-32');
        if (icon32) {{ icon32.setAttribute('href', base + 'favicon-32.png'); }}
        var icon16 = document.getElementById('nx-icon-16');
        if (icon16) {{ icon16.setAttribute('href', base + 'favicon-16.png'); }}
        var apple = document.getElementById('nx-icon-apple');
        if (apple) {{ apple.setAttribute('href', base + 'apple-touch-icon.png'); }}

        var svgIcon = document.createElement('link');
        svgIcon.setAttribute('rel', 'icon');
        svgIcon.setAttribute('type', 'image/svg+xml');
        svgIcon.setAttribute('href', base + 'logo.svg');
        document.head.appendChild(svgIcon);

        document.documentElement.setAttribute('data-brand', brand.slug);
        document.documentElement.style.setProperty('--brand-tile', brand.tileColor);
        document.documentElement.classList.add('is-branded');
    }}

    window.nxBrand = {{
        resolveDomain: resolveDomain,
        domain: function () {{ return domain; }},
        name: function () {{ return brand ? brand.name : ''; }},
        title: function (targetLang) {{
            if (!brand) {{ return ''; }}
            return targetLang === 'en' ? brand.adminTitleEn : brand.adminTitleVi;
        }},
        logo: function () {{ return brand ? 'brands/' + domain + '/logo.png' : 'img/logo.png'; }},
        defaultServer: function () {{ return brand ? brand.defaultServerHost : ''; }},
        defaultOrganization: function () {{ return brand ? brand.defaultOrganizationSlug : ''; }}
    }};
}})();
"""
    WASM_BRAND_JS.parent.mkdir(parents=True, exist_ok=True)
    WASM_BRAND_JS.write_text(script, encoding="utf-8")


def main() -> None:
    generate_default_nx_ios_icons()

    web_brands: dict[str, dict[str, str]] = {}
    portal_brands: list[tuple[str, dict[str, dict[str, str]]]] = []
    for folder in sorted(BRANDS_DIR.iterdir()):
        if not folder.is_dir() or folder.name == "nx":
            continue
        brand_json_path = folder / "brand.json"
        if not brand_json_path.exists():
            continue

        brand = json.loads(brand_json_path.read_text(encoding="utf-8"))
        validate_brand(brand, folder.name)
        tile_rgb = hex_to_rgb(brand["tileColor"])

        svg_path = folder / "source" / "logo.svg"
        png_path = folder / "source" / "logo.png"
        if not svg_path.exists() or not png_path.exists():
            raise FileNotFoundError(f"{folder.name}: source/logo.svg and source/logo.png are required")

        with Image.open(png_path) as raw:
            glyph = trim_glyph(raw)

        write_brand_props(brand, folder / "brand.props")
        portal_brands.append((brand["slug"], brand["portalColors"]))

        # Desktop
        desktop_dir = folder / "desktop"
        save_png(render_square_tile(glyph, 1024, 0.78, tile_rgb, opaque=True), desktop_dir / "logo.png")
        ico_frames = [
            render_square_tile(glyph, s, 0.76, tile_rgb, opaque=False, rounded=True)
            for s in (16, 24, 32, 48, 64, 128, 256)
        ]
        write_ico(desktop_dir / "logo.ico", ico_frames)

        # Android
        android_dir = folder / "android"
        save_png(
            render_square_tile(glyph, 192, 0.76, tile_rgb, opaque=False, rounded=True),
            android_dir / "mipmap-xxxhdpi" / "ic_launcher.png",
        )
        save_png(
            render_square_tile(glyph, 432, 252.0 / 432.0, None, opaque=False),
            android_dir / "mipmap-xxxhdpi" / "ic_launcher_foreground.png",
        )
        values_dir = android_dir / "values"
        values_dir.mkdir(parents=True, exist_ok=True)
        (values_dir / "colors.xml").write_text(
            '<?xml version="1.0" encoding="utf-8"?>\n'
            "<resources>\n"
            f'    <color name="ic_launcher_background">{brand["tileColor"].upper()}</color>\n'
            "</resources>\n",
            encoding="utf-8",
        )
        (values_dir / "strings.xml").write_text(
            '<?xml version="1.0" encoding="utf-8"?>\n'
            "<resources>\n"
            f'    <string name="app_name">{xml_escape(brand["displayName"])}</string>\n'
            "</resources>\n",
            encoding="utf-8",
        )
        svg_to_android_vector(svg_path, android_dir / "drawable" / "ic_stat_nx.xml")

        # iOS
        generate_ios_iconset(glyph, tile_rgb, folder / "ios" / "AppIcon.appiconset", glyph_ratio=0.76)

        # Web Admin Portal (W1)
        for domain in brand.get("webDomains", []):
            normalized_domain = str(domain).strip().lower()
            if not normalized_domain:
                continue
            if normalized_domain in web_brands:
                raise ValueError(f"Duplicate webDomain '{normalized_domain}'")
            generate_web_domain(brand, normalized_domain, glyph, svg_path, tile_rgb)
            web_brands[normalized_domain] = {
                "slug": brand["slug"],
                "name": brand["displayName"],
                "shortName": brand["shortName"],
                "adminTitleVi": brand["adminTitleVi"],
                "adminTitleEn": brand["adminTitleEn"],
                "themeColor": brand["themeColor"],
                "tileColor": brand["tileColor"],
                "defaultServerHost": brand.get("defaultServerHost", ""),
                "defaultOrganizationSlug": brand.get("defaultOrganizationSlug", ""),
            }

        print(f"Generated assets for brand '{folder.name}'")

    write_brand_js(web_brands)
    print(f"Wrote {WASM_BRAND_JS.relative_to(REPO_ROOT)}")
    write_brand_css(portal_brands)
    print(f"Wrote {WASM_BRAND_CSS.relative_to(REPO_ROOT)}")


if __name__ == "__main__":
    main()
