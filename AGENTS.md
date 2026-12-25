# DriverScout

- Start `feat/*`, `enhancement/*` and `fix/*` from current `dev`. Target work PRs at `dev`. Use English Conventional Commits.
- Release via a PR from `dev` to `master`. Create release tags and publish only with explicit owner approval. After release, bring `master` back into `dev` via a merge PR. Never rewrite shared history.
- Keep both permanent branches. Delete merged temporary branches after checking for outstanding work.
- Use Graphify for navigation when an existing graph is current. Keep `graphify-out/` and other generated indexes out of commits.
- Run `./scripts/test.ps1` on Windows before submitting changes.
