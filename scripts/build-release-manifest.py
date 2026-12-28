#!/usr/bin/env python3
"""Generate and optionally ECDSA P-256 sign <brand>-latest.json release channel manifests."""

from __future__ import annotations

import argparse
import base64
import datetime as dt
import hashlib
import json
import os
import tempfile
from pathlib import Path
from typing import Any


def compute_sha256_and_size(path: Path) -> tuple[str, int]:
    digest = hashlib.sha256()
    size = 0
    with path.open("rb") as handle:
        while chunk := handle.read(65536):
            digest.update(chunk)
            size += len(chunk)
    return digest.hexdigest().lower(), size


def build_canonical_payload(manifest: dict[str, Any]) -> bytes:
    """Matches ReleaseManifestVerifier.ComputeCanonicalPayloadBytes byte-for-byte."""
    canonical = {
        "artifacts": {
            key: {
                "fileName": str(entry.get("fileName", "")),
                "sha256": str(entry.get("sha256", "")),
                "sizeBytes": int(entry.get("sizeBytes", 0)),
                "url": str(entry.get("url", "")),
            }
            for key, entry in sorted((manifest.get("artifacts") or {}).items())
        },
        "brand": str(manifest.get("brand", "")),
        "channel": str(manifest.get("channel", "")),
        "minimumSupportedVersion": str(manifest.get("minimumSupportedVersion", "")),
        "publishedAtUtc": str(manifest.get("publishedAtUtc", "")),
        "releaseNotesUrl": str(manifest.get("releaseNotesUrl", "")),
        "schemaVersion": int(manifest.get("schemaVersion", 1)),
        "version": str(manifest.get("version", "")),
    }
    return json.dumps(canonical, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("utf-8")


def sign_payload(payload: bytes, private_key_pem: str) -> str:
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import ec

    key = serialization.load_pem_private_key(private_key_pem.encode("utf-8"), password=None)
    if not isinstance(key, ec.EllipticCurvePrivateKey):
        raise ValueError("Signing key must be an EC private key (P-256).")
    signature = key.sign(payload, ec.ECDSA(hashes.SHA256()))
    return base64.b64encode(signature).decode("ascii")


def verify_payload(payload: bytes, signature_b64: str, spki_b64: str) -> bool:
    from cryptography.exceptions import InvalidSignature
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import ec

    pub_bytes = base64.b64decode(spki_b64)
    pub_key = serialization.load_der_public_key(pub_bytes)
    if not isinstance(pub_key, ec.EllipticCurvePublicKey):
        return False
    try:
        pub_key.verify(base64.b64decode(signature_b64), payload, ec.ECDSA(hashes.SHA256()))
        return True
    except InvalidSignature:
        return False


def generate_keypair() -> tuple[str, str]:
    from cryptography.hazmat.primitives import serialization
    from cryptography.hazmat.primitives.asymmetric import ec

    private_key = ec.generate_private_key(ec.SECP256R1())
    private_pem = private_key.private_bytes(
        encoding=serialization.Encoding.PEM,
        format=serialization.PrivateFormat.PKCS8,
        encryption_algorithm=serialization.NoEncryption(),
    ).decode("utf-8")
    spki_der = private_key.public_key().public_bytes(
        encoding=serialization.Encoding.DER,
        format=serialization.PublicFormat.SubjectPublicKeyInfo,
    )
    return private_pem, base64.b64encode(spki_der).decode("ascii")


def create_manifest(
    brand: str,
    version: str,
    artifacts_spec: list[str],
    channel: str = "stable",
    release_notes_url: str = "",
    minimum_supported_version: str = "",
    published_at_utc: str = "",
    private_key_pem: str = "",
) -> dict[str, Any]:
    artifacts: dict[str, dict[str, Any]] = {}
    for spec in artifacts_spec:
        if "=" not in spec:
            raise ValueError(f"Invalid --artifact '{spec}'. Expected target=path|url")
        target, rest = spec.split("=", 1)
        if "|" not in rest:
            raise ValueError(f"Invalid --artifact '{spec}'. Expected target=path|url")
        file_str, url = rest.split("|", 1)
        file_path = Path(file_str)
        if not file_path.is_file():
            raise FileNotFoundError(f"Artifact file not found: {file_path}")
        if not url.startswith("https://"):
            raise ValueError(f"Artifact URL must use HTTPS: {url}")
        sha256_hex, size_bytes = compute_sha256_and_size(file_path)
        artifacts[target.strip()] = {
            "url": url.strip(),
            "sha256": sha256_hex,
            "sizeBytes": size_bytes,
            "fileName": file_path.name,
        }

    if not artifacts:
        raise ValueError("At least one --artifact must be provided.")

    timestamp = published_at_utc or dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    manifest: dict[str, Any] = {
        "schemaVersion": 1,
        "brand": brand.strip().lower(),
        "channel": channel.strip(),
        "version": version.strip().lstrip("vV"),
        "publishedAtUtc": timestamp,
        "releaseNotesUrl": release_notes_url.strip(),
        "minimumSupportedVersion": minimum_supported_version.strip(),
        "artifacts": artifacts,
        "signature": "",
    }

    if private_key_pem.strip():
        payload = build_canonical_payload(manifest)
        manifest["signature"] = sign_payload(payload, private_key_pem)

    return manifest


def run_self_test() -> None:
    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        sample_zip = tmp_path / "STO-1.2.3-windows-x64.zip"
        sample_zip.write_bytes(b"nx-release-manifest-self-test-payload")

        priv_pem, spki_b64 = generate_keypair()
        manifest = create_manifest(
            brand="sto",
            version="1.2.3",
            artifacts_spec=[f"win-x64={sample_zip}|https://github.com/ppn-systems/nx/releases/download/v1.2.3/STO-1.2.3-windows-x64.zip"],
            release_notes_url="https://github.com/ppn-systems/nx/releases/tag/v1.2.3",
            private_key_pem=priv_pem,
        )

        payload = build_canonical_payload(manifest)
        assert verify_payload(payload, manifest["signature"], spki_b64), "Signature verification failed"

        tampered = dict(manifest)
        tampered["version"] = "9.9.9"
        assert not verify_payload(build_canonical_payload(tampered), manifest["signature"], spki_b64), "Tampered payload should fail verification"
        print("build-release-manifest.py self-test passed.")


def main() -> None:
    parser = argparse.ArgumentParser(description="Build and sign per-brand release manifests.")
    subparsers = parser.add_subparsers(dest="command")

    parser.add_argument("--keygen", action="store_true", help="Generate a new ECDSA P-256 keypair.")
    parser.add_argument("--self-test", action="store_true", help="Run deterministic self-tests.")
    parser.add_argument("--generate", action="store_true", help="Generate a release manifest JSON file.")
    parser.add_argument("--brand", default="", help="Brand slug (for example nx or sto).")
    parser.add_argument("--version", default="", help="Semantic release version.")
    parser.add_argument("--channel", default="stable", help="Release channel name.")
    parser.add_argument("--release-notes-url", default="", help="HTTPS URL to release notes.")
    parser.add_argument("--minimum-supported-version", default="", help="Optional minimum supported version.")
    parser.add_argument("--published-at-utc", default="", help="Optional ISO-8601 UTC timestamp.")
    parser.add_argument("--artifact", action="append", default=[], help="Artifact mapping: target=file_path|https_url")
    parser.add_argument("--signing-key-pem-env", default="RELEASE_MANIFEST_SIGNING_KEY_PEM", help="Environment variable holding PEM private key.")
    parser.add_argument("--signing-key-file", default="", help="Optional path to PEM private key file.")
    parser.add_argument("--output", default="", help="Output JSON path.")

    args = parser.parse_args()

    if args.self_test:
        run_self_test()
        return

    if args.keygen:
        priv_pem, spki_b64 = generate_keypair()
        print("=== PRIVATE KEY PEM (store in GitHub secret RELEASE_MANIFEST_SIGNING_KEY_PEM) ===")
        print(priv_pem.strip())
        print("=== PUBLIC KEY SPKI BASE64 (store in brands/<slug>/brand.json releasePublicKeySpkiBase64) ===")
        print(spki_b64)
        return

    if args.generate:
        if not args.brand or not args.version or not args.output:
            raise SystemExit("--generate requires --brand, --version, and --output")
        pem = ""
        if args.signing_key_file:
            pem = Path(args.signing_key_file).read_text(encoding="utf-8")
        elif args.signing_key_pem_env:
            pem = os.environ.get(args.signing_key_pem_env, "")

        manifest = create_manifest(
            brand=args.brand,
            version=args.version,
            artifacts_spec=args.artifact,
            channel=args.channel,
            release_notes_url=args.release_notes_url,
            minimum_supported_version=args.minimum_supported_version,
            published_at_utc=args.published_at_utc,
            private_key_pem=pem,
        )
        out_path = Path(args.output)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"Wrote {out_path}")
        return

    parser.print_help()


if __name__ == "__main__":
    main()
