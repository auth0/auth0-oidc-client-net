# Git Workflow

## Branch Naming

- `release/<package>-<version>` — release branches (e.g. `release/core-4.1.0`); merging a release branch into master triggers the NuGet publish workflow
- `fix/<description>` — bug fixes
- `feat/<description>` — new features

## Versioning

Each releasable package (Core, Android, AndroidX, iOS, WPF, WinForms, UWP, MAUI) keeps its version in three places that must stay equal: `.version` (bumped by ship), `SdkVersion.cs` (rewritten by ship via the package's `.shiprc`; never hand-edit) and the `<version>` in `nuget/Auth0.OidcClient.<Name>.nuspec` (edited by hand in the release PR together with the release notes). The csproj `<Version>`/`<AssemblyVersion>` is not the version source. `VersionSyncTests` in `test/Auth0.OidcClient.Core.UnitTests` fails CI if they disagree, if a package has no `SdkVersion.cs`, or if a platform `Auth0Client` does not pass `SdkVersion.Current` to its `base(...)` call.

If a platform package's release starts using the new `Auth0ClientBase` constructor overload, raise its nuspec `Auth0.OidcClient.Core` dependency by hand in that release PR to the first Core release containing it, and release Core before or with the platform packages. See `src/Auth0.OidcClient.Core/references/pitfalls.md` (#3).

## Commit Messages

No enforced commit convention is detected. Keep messages short and descriptive. Reference issue numbers where applicable.

## Pull Requests

This repo is in the Auth0 org and has a local PR template (`.github/PULL_REQUEST_TEMPLATE.md`). Every PR must fill in:

- **Changes** — what changed and why, including any API surface changes, deprecated methods, or behavior differences
- **References** — links to support tickets, community posts, or issues
- **Testing** — how reviewers can verify the change; check all boxes that apply (unit tests, integration tests, tested on latest platform)
- **Checklist** — confirm you've read the Auth0 contribution and code-of-conduct guidelines, all tests pass, and all code guidelines in `CONTRIBUTING.md` are followed

Key rules from `CONTRIBUTING.md`:
- Maintain the existing minimum .NET framework/core support — do not raise the minimum target without prior discussion
- Keep PRs focused; change the minimum number of lines to achieve your goal
- Do not introduce breaking changes without prior discussion and approval
