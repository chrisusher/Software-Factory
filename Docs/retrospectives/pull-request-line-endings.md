# Pull request line endings retrospective

This records the reviewability issue found while updating PR #18. The finding
and proposed safeguards are documented here; they do not add a new CI check.

- **Reviewability:** PR #18 showed `CLI/InvestigateCommand.cs` as 340 additions
  and 362 deletions even though most lines were unchanged. The repository's
  `.gitattributes` declares C# files as text with CRLF worktree endings. Git
  normalized the local index to LF, but writing the worktree text through the
  GitHub Contents API stored CRLF bytes directly in the branch blob. GitHub
  then compared that blob with the LF base blob and displayed a whole-file
  replacement.
- **Upload handling:** When an agent writes a repository file through an API
  that bypasses Git's clean filters, it should encode the file using the
  canonical Git blob representation from `.gitattributes` before upload. For
  the current C# rules, upload LF text. Prefer a Git-based commit path when it
  is available so Git applies the repository's filters.
- **Review check:** Before asking for review, inspect the changed-file diff for
  whole-file replacements and compare whitespace-insensitive changes when the
  reported line counts look disproportionate to the code edits. Fix the blob
  line endings before proceeding; formatter and test success do not detect this
  GitHub API mismatch.
