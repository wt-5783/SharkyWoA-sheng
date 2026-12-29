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
    git show "$1:.gitmodules" | sed \
      -e 's|url = \.\./|url = https://github.com/SharkyWoA/|' \
      -e 's|url = https://github\.com/ZnCl2-Juenfy/|url = https://github.com/SharkyWoA/|'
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
    if [[ "${FORCE_DISPATCH:-false}" != true ]]; then
      REPO="$repo" DOWNSTREAM_WF="release-ci.yml" SYNC_WF="sync-upstream.yml" \
        CUR_HEAD="$(git rev-parse HEAD)" MAX_HEAD_FAILS=2 MAX_CONSECUTIVE_FAILS=3 \
        EVENT_NAME="${EVENT_NAME:-}" python3 - <<'PY'
import json, os, subprocess, sys

repo = os.environ["REPO"]
downstream_wf = os.environ["DOWNSTREAM_WF"]
sync_wf = os.environ["SYNC_WF"]
cur_head = os.environ["CUR_HEAD"]
max_head_fails = int(os.environ["MAX_HEAD_FAILS"])
max_consecutive_fails = int(os.environ["MAX_CONSECUTIVE_FAILS"])
event_name = os.environ.get("EVENT_NAME", "")
summary_path = os.environ.get("GITHUB_STEP_SUMMARY")

log_out = subprocess.check_output(
    ["git", "log", "--first-parent", "-n", "20", "--format=%H\t%an"], text=True
)
valid_shas = set()
found_human = False
for line in log_out.splitlines():
    if not line.strip():
        continue
    c_sha, author = line.split("\t", 1)
    valid_shas.add(c_sha)
    if author != "github-actions[bot]" and not author.endswith("[bot]"):
        found_human = True
        break

runs = json.loads(
    subprocess.check_output(
        ["gh", "api", f"repos/{repo}/actions/workflows/{downstream_wf}/runs?branch=main&per_page=20"],
        text=True,
    )
).get("workflow_runs", [])

fails_on_head = 0
consecutive_fails = 0
head_streak_open = True
for r in runs:
    if r.get("status") != "completed":
        continue
    r_sha = r.get("head_sha")
    if found_human and r_sha not in valid_shas:
        break
    conc = r.get("conclusion")
    if conc == "success":
        break
    if conc in ("cancelled", "skipped", "neutral", None):
        continue
    if conc in ("failure", "timed_out", "startup_failure"):
        consecutive_fails += 1
        if r_sha == cur_head and head_streak_open:
            fails_on_head += 1
        else:
            head_streak_open = False

if fails_on_head >= max_head_fails or consecutive_fails >= max_consecutive_fails:
    if event_name == "schedule":
        subprocess.check_call(
            ["gh", "api", "-X", "PUT", f"repos/{repo}/actions/workflows/{sync_wf}/disable"]
        )
        msg = (
            f"Downstream {downstream_wf} hit circuit breaker "
            f"(same-commit failures: {fails_on_head}/{max_head_fails}, "
            f"consecutive failures: {consecutive_fails}/{max_consecutive_fails}). "
            f"Refusing to dispatch another build and automatically disabled {sync_wf}."
        )
        print(f"::error::{msg}")
        if summary_path:
            with open(summary_path, "a", encoding="utf-8") as f:
                f.write(
                    f"### ⛔ 下游构建连续失败，已熔断暂停自动同步\n"
                    f"- `{downstream_wf}` 近期失败统计：同提交连续失败 **{fails_on_head}/{max_head_fails}**，累计连续失败 **{consecutive_fails}/{max_consecutive_fails}**。\n"
                    f"- 为避免重复浪费 CI 资源与邮件刷屏，已拒绝继续触发构建并自动禁用 `{sync_wf}`。\n"
                    f"- 修复问题后，推送修复提交（自动清零计数）或手动成功运行一次 `{downstream_wf}`（亦可在 `Sync Upstream` 中勾选 `force_dispatch` 强制触发一次），然后恢复定时同步：\n"
                    f"```bash\ngh workflow enable {sync_wf} -R {repo}\n```\n"
                )
    else:
        msg = (
            f"Downstream {downstream_wf} hit circuit breaker "
            f"(same-commit failures: {fails_on_head}/{max_head_fails}, "
            f"consecutive failures: {consecutive_fails}/{max_consecutive_fails}). "
            f"Refusing to dispatch. Push a fix commit or re-run with force_dispatch=true."
        )
        print(f"::error::{msg}")
        if summary_path:
            with open(summary_path, "a", encoding="utf-8") as f:
                f.write(
                    f"### ⛔ 下游构建连续失败，本次拦截派发\n"
                    f"- `{downstream_wf}` 同提交失败 **{fails_on_head}/{max_head_fails}**，累计连续失败 **{consecutive_fails}/{max_consecutive_fails}**。\n"
                    f"- 手动触发不会禁用 `{sync_wf}`；如已修复外部问题，请勾选 `force_dispatch=true` 重试，或直接推送修复提交。\n"
                )
    sys.exit(1)

print(
    f"Downstream {downstream_wf} circuit breaker OK "
    f"(same-commit: {fails_on_head}/{max_head_fails}, consecutive: {consecutive_fails}/{max_consecutive_fails})."
)
PY
    else
      echo "Bypassing downstream circuit breaker (force_dispatch=true)." | tee -a "$GITHUB_STEP_SUMMARY"
    fi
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
