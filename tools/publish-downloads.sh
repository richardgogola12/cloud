#!/usr/bin/env bash
# Stále aktuálne odkazy na stiahnutie: vydanie s pevnou značkou „aplikacie“, do ktorého každý build nahrá najnovší súbor.
#   https://github.com/<repo>/releases/download/aplikacie/cloud-android.apk
#   https://github.com/<repo>/releases/download/aplikacie/cloud-windows.exe
# Použitie (v GitHub Actions, GH_TOKEN nastavený): tools/publish-downloads.sh súbor [súbor…]
set -euo pipefail
R="${GITHUB_REPOSITORY:?}"
TAG=aplikacie
if ! gh release view "$TAG" -R "$R" >/dev/null 2>&1; then
  gh release create "$TAG" -R "$R" --target main --latest=false --title "Aplikácie na stiahnutie (vždy najnovšie)" --notes "Pripravuje sa…" || true
fi
for f in "$@"; do gh release upload "$TAG" "$f" -R "$R" --clobber; done
latest() { gh api "repos/$R/releases?per_page=100" --jq "[.[] | select(.tag_name | startswith(\"$1\"))][0].tag_name // \"zatiaľ žiadna\"" | sed "s/^$1//"; }
A=$(latest android-v); W=$(latest windows-v); S=$(latest server-v)
B="https://github.com/$R/releases/download/$TAG"
NOTES=$(cat <<EOT
Odkazy na tejto stránke sú **vždy na najnovšiu verziu** – každé nové zostavenie sem nahrá aktuálny súbor.

| Aplikácia | Verzia | Stiahnuť |
|---|---|---|
| Android | $A | [cloud-android.apk]($B/cloud-android.apk) |
| Windows | $W | [cloud-windows.exe]($B/cloud-windows.exe) |
| Server | $S | [vydania servera](https://github.com/$R/releases?q=server-v) |

**Android:** otvor odkaz v telefóne, stiahni APK a nainštaluj ho (povoľ inštaláciu z prehliadača). Ďalej sa aplikácia aktualizuje sama.
**Windows:** stiahni a spusti \`cloud-windows.exe\` – nainštaluje sa bez práv administrátora a ďalej sa aktualizuje sama. Ak SmartScreen zobrazí upozornenie: *Ďalšie informácie → Spustiť aj tak*.

Odkaz na túto stránku: https://github.com/$R/releases/tag/$TAG
EOT
)
gh release edit "$TAG" -R "$R" --latest=false --title "Aplikácie na stiahnutie (vždy najnovšie)" --notes "$NOTES"
