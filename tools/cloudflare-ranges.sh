#!/usr/bin/env bash
# Writes cloudflare-ips.caddy, the address ranges that Caddy trusts to name the visitor, from the lists that
# Cloudflare publishes. With --check, changes nothing and exits 1 if the file is out of date.
set -euo pipefail

usage() {
    printf 'Usage: %s [-h|--help] [--check]\n\nRewrites cloudflare-ips.caddy from https://www.cloudflare.com/ips-v4 and ips-v6.\n' "$0"
}

check=false
case "${1:-}" in
    -h | --help)
        usage
        exit 0
        ;;
    --check) check=true ;;
    ?*)
        usage >&2
        exit 2
        ;;
esac
if [ "$#" -gt 1 ]; then
    usage >&2
    exit 2
fi

cd "$(dirname "$0")/.."
target=cloudflare-ips.caddy

fetch() {
    curl --fail --silent --show-error --max-time 30 "https://www.cloudflare.com/$1"
}

ranges=$(
    {
        fetch ips-v4
        # The first list may end without a newline.
        echo
        fetch ips-v6
    } | tr -d '\r' | sed '/^$/d'
)
# Each line must be an address range; anything else means the lists changed shape.
if [ -z "$ranges" ] || printf '%s\n' "$ranges" | grep -Evq '^([0-9]{1,3}\.){3}[0-9]{1,3}/[0-9]{1,2}$|^[0-9a-fA-F:]+/[0-9]{1,3}$'; then
    printf 'Cloudflare returned something other than address ranges.\n' >&2
    exit 1
fi

content=$(
    printf '# Cloudflare address ranges that Caddy trusts to name the visitor in CF-Connecting-IP.\n'
    printf '# Rewrite this file with tools/cloudflare-ranges.sh; do not edit it by hand.\n'
    printf 'trusted_proxies static %s\n' "$(printf '%s\n' "$ranges" | paste -sd ' ' -)"
)

if [ "$check" = true ]; then
    if [ "$content" = "$(cat "$target")" ]; then
        printf '%s is up to date.\n' "$target"
        exit 0
    fi
    printf '%s is out of date; run tools/cloudflare-ranges.sh.\n' "$target" >&2
    exit 1
fi

printf '%s\n' "$content" >"$target"
printf 'Wrote %s with %s ranges.\n' "$target" "$(printf '%s\n' "$ranges" | wc -l | tr -d ' ')"
