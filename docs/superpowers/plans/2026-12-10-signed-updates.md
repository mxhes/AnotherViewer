# Signed Updates Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Releases carry an ECDSA signature made in the release workflow; the viewer installs only updates whose signature matches a built-in public key.

**Architecture:** `UpdateSignature` in Core signs/verifies (built-in `System.Security.Cryptography.ECDsa`). `UpdateChecker` also requires a `.sig` asset; `UpdateDownloader` downloads and verifies it before extraction. The Research tool gets `keygen`. The release workflow signs with the secret `RELEASE_SIGNING_KEY`.

**Tech Stack:** .NET 11, ECDSA P-256 / SHA-256, GitHub Actions (pwsh), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-signed-updates-design.md`

## Global Constraints

- Algorithm: `ECDsa` on `ECCurve.NamedCurves.nistP256`, `HashAlgorithmName.SHA256`, `DSASignatureFormat.IeeeP1363FixedFieldConcatenation`, signature over the whole zip file; `.sig` = base64 text (ASCII, no newline).
- Public keys: `UpdateSignature.TrustedKeys` — `IReadOnlyList<string>` of SubjectPublicKeyInfo base64; verification passes if any key verifies.
- Refusal text: `This update is not signed by the AnotherViewer maintainer and was not installed.`
- Secret name `RELEASE_SIGNING_KEY` (PKCS#8 PEM). Never print, log, commit or read the private key; tests use keys generated at runtime.
- Tag release without the secret → the workflow fails before `gh release create`.
- No setting to bypass the check.

## Review Focus

- A release without a `.sig` asset: not offered as installable (or refused) with the refusal text, no exception (Task 1).
- A `.sig` with garbage/base64 of the wrong length: refused, not a crash (Task 1).
- Signature valid for a different zip (swapped zip, original sig): refused (Task 1).
- `TrustedKeys` empty (key not set up yet): every update refused with the refusal text — never "accept all" (Task 1).
- Auto-install-on-close with a bad signature: nothing staged, nothing swapped, logged once (Task 1).

---

### Task 1: Sign and verify in Core; wire into the updater

**Files:**
- Create: `AnotherViewer.Core/Updates/UpdateSignature.cs`
- Modify: `AnotherViewer.Core/Updates/UpdateChecker.cs` (`UpdateInfo` gains trailing `Uri? SignatureUrl`; the asset `<zip>.sig` is looked up like the `.sha256`; a release without it yields `SignatureUrl == null`)
- Modify: `AnotherViewer.Core/Updates/UpdateDownloader.cs` (`PrepareAsync`: after the SHA-256 check and before `ExtractSafely`, download the `.sig` and verify; on failure delete the download and throw `UpdateSignatureException` with the refusal text)
- Modify: `AnotherViewer.Core/ViewModels/UpdateViewModel.cs` (show `UpdateSignatureException.Message` as the status; no retry loop)
- Test: `AnotherViewer.Tests/UpdateSignatureTests.cs`, extend the existing downloader/checker tests

**Interfaces:**
- Produces:
  - `public static class UpdateSignature` — `IReadOnlyList<string> TrustedKeys { get; }` (initially empty — the maintainer fills it in Task 3); `string Sign(Stream data, string privateKeyPem)`; `bool Verify(Stream data, string signatureBase64, IReadOnlyList<string> publicKeys)` (never throws; false on any malformed input); `(string PrivateKeyPem, string PublicKeyBase64) CreateKeyPair()`.
  - `public sealed class UpdateSignatureException(string message) : Exception(message)`.
  - `UpdateDownloader` gains an optional constructor parameter `IReadOnlyList<string>? trustedKeys = null` (default `UpdateSignature.TrustedKeys`) so tests inject runtime keys.

- [ ] **Step 1: Write the failing tests**
  - `SignThenVerify_RoundTrips`, `Verify_OtherData_False`, `Verify_OtherKey_False`, `Verify_GarbageSignature_FalseNoThrow`, `Verify_EmptyKeyList_False`, `Verify_AnyOfSeveralKeys_True`.
  - Downloader (existing fake HTTP handler pattern): `Prepare_ValidSignature_Extracts`, `Prepare_MissingSig_Refuses_AndLeavesNothingStaged`, `Prepare_SwappedZip_Refuses`.
  - Checker: `Check_ReadsTheSigAsset`, `Check_NoSigAsset_SignatureUrlNull`.
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --nologo -v q --filter "FullyQualifiedName~UpdateSignatureTests|FullyQualifiedName~UpdateDownloader|FullyQualifiedName~UpdateChecker"` — fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS; full suite passes.
- [ ] **Step 5: Commit** — `git commit -m "feat: verify release signatures before installing an update"`

---

### Task 2: `keygen` and signing in the release workflow

**Files:**
- Modify: `AnotherViewer.Research/Program.cs` (command `keygen --out <file>`: refuses to overwrite an existing file; writes the PEM; prints only `Public key (paste into UpdateSignature.TrustedKeys):` and the base64; prints the hint `Get-Content -Raw <file> | gh secret set RELEASE_SIGNING_KEY` (PowerShell has no `<` redirection) and "then delete the file")
- Modify: `.github/workflows/release.yml` (after "Zip and checksum": a pwsh step with `env: RELEASE_SIGNING_KEY: ${{ secrets.RELEASE_SIGNING_KEY }}` that, if the variable is empty, throws on a tag run and writes a notice on a dry run; otherwise signs the zip with .NET's `ECDsa.ImportFromPem` + `SignData` per Global Constraints (inline in pwsh, no key echo) and writes `<zip>.sig`; add `<zip>.sig` to `gh release create` and to the dry-run artifact paths)
- Modify: `README.md` (Updates: signatures, what a refusal means; Releasing: one-time key setup and rotation)
- Test: `AnotherViewer.Tests/ResearchKeygenTests.cs` (`Keygen_WritesPem_PrintsPublicKey_DoesNotOverwrite` — temp file; asserts the PEM is not in stdout)

- [ ] **Step 1: Write the failing test**, run it (fails), implement `keygen`, run it (passes).
- [ ] **Step 2: Workflow and README.** Check the pwsh signing snippet locally against a throwaway key from `keygen` and a dummy zip, then verify with `UpdateSignature.Verify` (a test-only console call or a quick xUnit test that runs the same snippet is fine; no real key involved).
- [ ] **Step 3: Build and all tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings), `dotnet test AnotherViewer.Tests --nologo -v q`.
- [ ] **Step 4: Commit** — `git commit -m "feat: keygen and release signing"`

---

### Task 3: Maintainer key setup (the user does this; the session waits)

- [ ] **Step 1: Ask the user** to run, in their own terminal (the session must not run it or read the file):
  `dotnet run --project AnotherViewer.Research -- keygen --out $env:USERPROFILE\anotherviewer-signing.pem`
  then `Get-Content -Raw $env:USERPROFILE\anotherviewer-signing.pem | gh secret set RELEASE_SIGNING_KEY` and delete the file (or keep it in a password manager), and to paste the printed **public** key into the chat.
- [ ] **Step 2:** Put the public key into `UpdateSignature.TrustedKeys`; add a test `TrustedKeys_HasTheMaintainerKey` (non-empty, parses as SPKI P-256).
- [ ] **Step 3:** Full tests pass; commit — `git commit -m "chore: maintainer release signing key"`.
- [ ] **Step 4:** Tell the user: the next tagged release is signed automatically; a manual dry run (Actions tab) now produces a `.sig` they can check.
