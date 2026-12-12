#!/usr/bin/env bash
set -euo pipefail

repository=$1
pull_number=$2
administrator_id=$3

if ! [[ "$pull_number" =~ ^[1-9][0-9]*$ && "$administrator_id" =~ ^[1-9][0-9]*$ ]]; then
    echo "A pull request number and administrator ID are required." >&2
    exit 1
fi

pull=$(gh api "repos/$repository/pulls/$pull_number")
head=$(jq -er 'select(.state == "open" and .draft == false and .base.ref == "main") | .head.sha' <<< "$pull")
if ! [[ "$head" =~ ^[a-f0-9]{40}$ ]]; then
    echo "The pull request must be open and ready for review against main." >&2
    exit 1
fi

if ! gh api --paginate --slurp "repos/$repository/pulls/$pull_number/reviews?per_page=100" |
    jq -e --arg user "$administrator_id" --arg head "$head" '
        flatten
        | map(select((.user.id | tostring) == $user and
            (.state == "APPROVED" or .state == "CHANGES_REQUESTED" or .state == "DISMISSED")))
        | sort_by(.submitted_at, .id)
        | last
        | .state == "APPROVED" and .commit_id == $head
    ' >/dev/null; then
    echo "The administrator must approve the current pull request commit." >&2
    exit 1
fi

printf '%s\n' "$head"
