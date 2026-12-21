#!/usr/bin/env bash
set -euo pipefail

git config user.name "github-actions[bot]"
git config user.email "41898282+github-actions[bot]@users.noreply.github.com"
git remote add upstream https://github.com/SharkyWoA/SharkyWoA-sheng.git
git fetch --no-tags --no-recurse-submodules upstream main
sha=$(git rev-parse upstream/main)
repo=$GITHUB_REPOSITORY
tag="v$(git show -s --format=%cs "$sha" | tr - .)-wt.${sha:0:12}"
echo "### Upstream $sha → $tag" >> "$GITHUB_STEP_SUMMARY"

if ! git merge-base --is-ancestor "$sha" HEAD; then
  base=$(git merge-base HEAD "$sha")
  workflows_changed=false
  if ! git diff --quiet "$base" "$sha" -- .github/workflows; then
    workflows_changed=true
  fi
  if [[ "$workflows_changed" == true && "${HAS_SYNC_TOKEN:-false}" != true ]]; then
    changed_list=$(git diff --name-only "$base" "$sha" -- .github/workflows | tr '\n' ' ')
    echo "::error::Upstream changed workflows (${changed_list}) and SYNC_TOKEN is not configured. Refusing to discard upstream workflow updates and dispatch a mismatched release. Configure a repo+workflow SYNC_TOKEN secret or merge manually: https://github.com/SharkyWoA/SharkyWoA-sheng/compare/$base...$sha"
    {
      echo "✘ Upstream changed \`.github/workflows/*\` (${changed_list}) without \`SYNC_TOKEN\`."
      echo "Review [upstream diff](https://github.com/SharkyWoA/SharkyWoA-sheng/compare/$base...$sha) and configure \`SYNC_TOKEN\` (repo + workflow) or merge manually."
    } >> "$GITHUB_STEP_SUMMARY"
    exit 1
  fi
  if ! git merge --no-ff --no-commit "$sha"; then
    git rev-parse --verify MERGE_HEAD >/dev/null || exit 1
  fi
  # Resolve only the known fork URL rewrite. Never discard custom edits.
  normalize_modules() {
    git show "$1:.gitmodules" | sed 's|url = \.\./|url = https://github.com/SharkyWoA/|'
  }
  if normalize_modules "$base" | cmp -s - <(git show HEAD:.gitmodules); then
    normalize_modules "$sha" > .gitmodules
    git add .gitmodules
  fi
  if [[ -n $(git diff --name-only --diff-filter=U) ]]; then
    git diff --name-only --diff-filter=U
    git merge --abort || true
    echo "::error::Resolve upstream merge conflicts on main before releasing."
    exit 1
  fi
  git commit -m "Sync SharkyWoA/SharkyWoA-sheng at ${sha:0:12} [skip ci]"
  git push origin HEAD:refs/heads/main
  echo "Merged upstream into main." >> "$GITHUB_STEP_SUMMARY"
fi

# Use published assets as the checkpoint, not the merge. A failed build can
# therefore be retried by the next sync without another upstream commit.
if assets=$(gh api "repos/$repo/releases/tags/$tag" --jq \
    'select(.draft == false) | .assets[] | select(.state == "uploaded" and .size > 0) | .name' \
    2>"$RUNNER_TEMP/release-error"); then
  zip="SharkyWoA-sheng-installer-$tag.zip"
  if ! grep -Fxq "$zip" <<<"$assets" || ! grep -Fxq "$zip.sha256" <<<"$assets" || ! grep -Fxq "$zip.sha256.sig" <<<"$assets"; then
    echo "::error::Existing release $tag is incomplete. Refusing to overwrite it."
    exit 1
  fi
  echo "Already published $tag. No build needed." | tee -a "$GITHUB_STEP_SUMMARY"
elif grep -q 'HTTP 404' "$RUNNER_TEMP/release-error"; then
  running=$(gh api "repos/$repo/actions/workflows/release-ci.yml/runs?branch=main&per_page=30" \
    --jq '[.workflow_runs[] | select(.status != "completed")] | length')
  if (( running )); then
    echo "Release in progress. Recheck on next sync." | tee -a "$GITHUB_STEP_SUMMARY"
  else
    gh workflow run release-ci.yml -R "$repo" --ref main -f "tag=$tag" \
      -f "upstream_sha=$sha" -f publish_release=true -f draft=false -f rebuild_uefi=true -f rebuild_adreno=true
    echo "Dispatched release for $tag." >> "$GITHUB_STEP_SUMMARY"
  fi
else
  cat "$RUNNER_TEMP/release-error" >&2
  exit 1
fi

# Mirroring tags is independent of publishing. Releases only run by dispatch.
if [[ $SYNC_TAGS == true ]]; then
  git fetch --quiet --no-tags --no-recurse-submodules --prune upstream '+refs/tags/*:refs/upstream-tags/*'
  missing=()
  while read -r oid ref; do
    name=${ref#refs/upstream-tags/}
    if old=$(git rev-parse --verify --quiet "refs/tags/$name"); then
      if [[ $old != "$oid" ]]; then
        echo "Keeping fork tag $name ($old), upstream points to $oid."
      fi
    else
      missing+=("$ref:refs/tags/$name")
    fi
  done < <(git for-each-ref --format='%(objectname) %(refname)' refs/upstream-tags/)
  if (( ${#missing[@]} )); then
    git push origin "${missing[@]}"
  fi
  echo "Copied ${#missing[@]} missing upstream tags." >> "$GITHUB_STEP_SUMMARY"
fi
