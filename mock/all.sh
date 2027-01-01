#!/bin/bash
# Fresh copy of the portal's CSS, the changes, the pages.
set -e
cd "$(dirname "$0")"; cp css/mock-only.css ../tmp/mo.css
cp ../repo/wasm/Nx.Web/wwwroot/css/*.css css/; cp ../tmp/mo.css css/mock-only.css
python3 patch.py; python3 layout.py; python3 review.py; node build.mjs
