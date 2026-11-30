#!/usr/bin/env bash
# Prints, for each branch entry in CHANGELOG.md, the facts only git knows: the merge time, the pull
# request, and the branch's commits. Times are UTC. The changelog itself never records them.
set -euo pipefail

usage() {
    printf 'Usage: %s [-h|--help] [<revision>]\n\nReads merges reachable from <revision> (default: HEAD).\n' "$0"
}

revision=HEAD
case "${1:-}" in
    -h | --help)
        usage
        exit 0
        ;;
    -*)
        usage >&2
        exit 2
        ;;
    ?*) revision=$1 ;;
esac
if [ "$#" -gt 1 ]; then
    usage >&2
    exit 2
fi

cd "$(dirname "$0")/.."
git rev-parse --verify --quiet "${revision}^{commit}" >/dev/null || {
    printf 'Unknown revision: %s\n' "$revision" >&2
    exit 1
}

# One line per merge: full id, epoch seconds, subject.
merges=$(git log --merges --format='%H%x09%ct%x09%s' "$revision")

utc() {
    TZ=UTC git log -1 --date=format-local:%Y-%m-%dT%H:%M:%SZ --format=%cd "$1"
}

# A branch with several entries is listed once.
sed -n 's/^## \([^[ :][^ :]*\): .*/\1/p' CHANGELOG.md | awk '!seen[$0]++' | while read -r branch; do
    printf '%s\n' "$branch"
    found=0
    while IFS=$'\t' read -r id _ subject; do
        case "$subject" in
            "Merge pull request #"*" from "*"/$branch") ;;
            *) continue ;;
        esac
        found=1
        request=${subject#Merge pull request }
        printf '  merged %s, pull request %s, merge %s\n' "$(utc "$id")" "${request%% *}" "${id:0:7}"
        TZ=UTC git log --reverse --date=format-local:%Y-%m-%dT%H:%M:%SZ --format='    %h %cd %s' "$id^1..$id^2"
    done <<<"$merges"
    if [ "$found" -eq 0 ]; then
        printf '  no merged pull request found\n'
    fi
done
