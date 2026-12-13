# AI Policy

This page says how AI is used in this project and what applies when you contribute with it.

## How this project uses AI

Large parts of this project were written with an AI assistant, directed and
reviewed by the maintainer, who is responsible for the result. If something looks
wrong, please open an issue.

## Contributing with AI

AI-assisted contributions are welcome, whichever tool you use. These rules apply:

- **You are the author.** You have read every line you submit and can explain it in
  review.
- **Test it yourself.** AI writes code that looks right and is wrong. Read the diff and
  run the checks below before you open the pull request.
- **Say that you used AI.** State it in the pull request, together with how you
  checked the result. This is required. It does not count against you.
- **Keep it focused.** One change per pull request, without unrelated refactoring,
  renaming or reformatting.
- **Mind licence and origin.** You make sure that the contribution may be published
  under the project's [MIT license](LICENSE) and that nothing in it was copied from
  a source that does not allow this.
- **No secrets or personal data** in prompts or in the code.

For this project in particular:

- **No manufacturer material.** Do not feed decompiled code, firmware or other material from Sennheiser, Sonova or Qualcomm to an AI and submit what comes out. The clean-room rules in [CONTRIBUTING.md](CONTRIBUTING.md) apply to AI output as well.
- **No guessed commands.** An AI will invent command IDs and payloads that look right. New commands must be verified on real hardware.
- **Linux app:** it has its own checks: `ruff check` and `python3 -m unittest discover -s linux/tests`.

The checks:

```sh
dotnet build Momentum4Control.slnx -c Release
dotnet test --solution Momentum4Control.slnx -c Release
dotnet format Momentum4Control.slnx --verify-no-changes
```

## Issues and security reports

Only report what you have reproduced yourself. An AI may help you find a problem or
write it up, but the steps, versions and logs have to be real.
Security problems go the way described in [SECURITY.md](SECURITY.md).

## Autonomous agents

No pull requests or issues from AI agents without a person who has checked them and
answers for them. Bots set up by the maintainer, such as Dependabot, are exempt.

## What happens otherwise

Contributions and reports that are clearly unchecked AI output are closed without a
detailed review. You are welcome to come back with a checked version.
