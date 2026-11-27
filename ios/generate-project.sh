#!/usr/bin/env bash
# XcodeGen 2.49 omits `package =` on XCSwiftPackageProductDependency for local
# packages, which yields "Missing package product 'WireGuardKit'". Patch after generate.
set -euo pipefail
cd "$(dirname "$0")"

xcodegen generate

python3 <<'PY'
from pathlib import Path
import re

path = Path("Tiskarny.xcodeproj/project.pbxproj")
text = path.read_text()

m = re.search(
    r'(\w+) /\* XCLocalSwiftPackageReference "Vendor/wireguard-apple" \*/',
    text,
)
if not m:
    raise SystemExit("local package reference Vendor/wireguard-apple not found")
pkg_id = m.group(1)

pattern = re.compile(
    r"(isa = XCSwiftPackageProductDependency;\n)"
    r"(?:\t\t\tpackage = [^\n]+\n)?"
    r"(\t\t\tproductName = WireGuardKit;)",
)
replacement = (
    f'\\1\t\t\tpackage = {pkg_id} /* XCLocalSwiftPackageReference "Vendor/wireguard-apple" */;\n\\2'
)
new_text, n = pattern.subn(replacement, text)
if n == 0:
    raise SystemExit("no WireGuardKit product dependencies to patch")
path.write_text(new_text)
print(f"Linked WireGuardKit product → local package ({n} deps)")
PY
