# Media history purge (#777)

Removes every media file outside `Assets/`/`Packages/` (the `scripts/ci/check_media.py` rule) and everything under
`.claude/` from the **whole git history**, then force-pushes. The repo is public: until this runs, old commits still
serve the store images, showcase videos, screenshots and a committed `.claude/settings.local.json`.

Every commit SHA changes. Run it once, in a quiet window, by the owner.

## Rehearsal result (2026-12-08)

Done on a throwaway mirror, nothing pushed:
- `find` before: **50 paths, 93 blobs, 18.4 MB** (`docs/showcase` 10.6, `docs/store` 3.0, `docs/media` 2.1,
  `.claude/new-files` 1.7, `docs/balance` 0.9, rest small). After the rewrite: **0 paths**.
- 1822 commits rewritten in about 25 s with `uvx git-filter-repo` (no install needed).
- `compare`: 9 of 12 branches identical. `main` and `develop` changed because they still track media (see
  prerequisite 2); `feat/c1-managers-out` changed only because another session pushed to it after the clone.
- Found: a mirror clone carries ~670 `refs/pull/*` refs, which GitHub refuses on push, so **don't use
  `git push --mirror`**; push branches and tags only (step 5).

## Prerequisites

1. **No open PRs and no one pushing.** Merge or close every PR; stop every Claude session and the CI runner jobs.
   Announce a freeze in the staff Discord channel. A branch pushed during the window either brings the old history
   back or is lost.
2. **`main` and `develop` must not link removed files.** `main`'s README embeds `docs/media/*.png` and
   `docs/showcase/index.html` (GitHub Pages) plays `docs/showcase/*.mp4`. `release/0.6` already uses the hosted
   copies on clemteksoftworks.com and has no `docs/showcase/`, so promote 0.6 to `develop` and `main` first.
   Re-run `compare` in the rehearsal: `main` and `develop` should then be identical too.
3. **Branch protection:** allow force pushes on `main`, `develop` and `release/**` for the push (Settings >
   Branches / Rulesets), and restore it right after.

## Steps

Paths below use `E:/purge777`; any folder outside the repo works.

1. Back up (keep until step 8 is done):
   ```
   git clone --mirror git@github.com:aclemetson/mobile-idle-builder.git E:/purge777/backup.git
   ```
2. Work copy:
   ```
   git clone --mirror git@github.com:aclemetson/mobile-idle-builder.git E:/purge777/work.git
   python -I scripts/maintenance/media_history.py find E:/purge777/work.git E:/purge777/paths.txt
   ```
   Read `paths.txt`: only media, `.claude/` and nothing the game needs.
3. Rewrite (run inside `E:/purge777/work.git`):
   ```
   uvx git-filter-repo --invert-paths --path .claude/ --paths-from-file E:/purge777/paths.txt
   ```
4. Verify, from a normal clone with a fresh `git fetch`:
   ```
   python -I scripts/maintenance/media_history.py find E:/purge777/work.git E:/purge777/after.txt     # 0 paths
   python -I scripts/maintenance/media_history.py compare . E:/purge777/work.git                    # all identical
   ```
   Any `NON-MEDIA FILES DROPPED`, `MISSING` or `SKIPPED` line: stop and find out why.
5. Push branches and tags (filter-repo removed `origin` on purpose):
   ```
   git -C E:/purge777/work.git remote add origin git@github.com:aclemetson/mobile-idle-builder.git
   git -C E:/purge777/work.git push --force origin "refs/heads/*:refs/heads/*" "refs/tags/*:refs/tags/*"
   ```
   Restore branch protection.
6. GitHub caches: old SHAs stay reachable through closed PR refs and cached views. Open a GitHub Support request
   ("remove sensitive data", run garbage collection and drop cached views) and list the removed folders.
7. Re-clone everywhere: the owner machine (main folder and every worktree), and the `server-windows` runner's
   workspace. **Never push from an old clone**: it brings the old history back. Re-create worktrees from the new
   clone.
8. Check: a fresh PR runs CI green; Release Internal and Release iOS still build; Version Code Guard passes. Build
   tags (`build/android/<v>`) now point at rewritten commits; nothing else pins a SHA. Then delete
   `E:/purge777`.

## Rollback

Before step 7, push the backup back: `git -C E:/purge777/backup.git push --force origin "refs/heads/*:refs/heads/*"
"refs/tags/*:refs/tags/*"` (branch protection relaxed again).
