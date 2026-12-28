---
name: repo-verification
description: "Use whenever you create or change code in this repository. Build first, apply formatting next, then run tests."
---

# Repo verification

For every code change, run these steps in order from the repository root:

1. Build the solution:

   ```sh
   dotnet build AI-Factory.slnx --configuration Release --no-restore --warnaserror
   ```

   The build must complete with zero warnings and zero errors. Fix every
   warning before continuing; `--warnaserror` makes the build fail if a warning
   remains.

2. Apply both repository formatters:

   ```sh
   dotnet format whitespace AI-Factory.slnx --no-restore
   dotnet format analyzers AI-Factory.slnx --diagnostics AT0001 AT0002 --severity info --no-restore
   ```

   Then verify both formatters with the same commands and `--verify-no-changes`.

3. Run the NUnit suite:

   ```sh
   dotnet test AI-Factory.slnx --configuration Release --no-build --no-restore
   ```

If a step fails, fix the cause and restart at the build step. Report any command
that cannot run and its error; do not report verification as passing unless all
three steps complete successfully.
