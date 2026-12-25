# Contributing to DriverScout

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows x64. Start `feat/*`, `enhancement/*` or `fix/*` from the latest `dev`. Use Graphify when a current graph is available. Keep generated indexes such as `graphify-out/` out of commits.

    git clone https://github.com/Lanakod/DriverScout.git
    cd DriverScout
    git switch -c fix/device-filter
    ./scripts/build.ps1
    ./scripts/test.ps1

Use the repository's EditorConfig settings. Keep WinForms and Windows API calls in DriverScout.App and portable logic in DriverScout.Core. Exercise changes with the xUnit suite and test affected UI flows on Windows. The Debug build supports synthetic PnP devices with the --fixture argument.

Use [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/) in English. Open a pull request against `dev` with a linked issue, test results and screenshots for UI changes. Remove merged topic branches after checking for outstanding work.

Open release PRs from `dev` to `master`. Obtain explicit owner approval before creating a release tag on a commit in the history of `master`. After publication, merge `master` back into `dev` through a PR. Preserve both branches and their history.

Dependabot targets `dev` for weekly NuGet and GitHub Actions version updates. Security updates target the default branch (`master`). Bring merged security fixes back into `dev` via a merge PR.

Contributions must comply with [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE). Check the license of any test or production dependency and document additions in the pull request.
