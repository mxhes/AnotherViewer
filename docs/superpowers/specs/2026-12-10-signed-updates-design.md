# Signed updates — design

Agreed 2026-12-10. Backlog item 13. Short design.

## Why

The updater checks a `.sha256` that sits in the same GitHub release as the zip, so it only catches broken downloads.
Anyone able to replace release files could replace both. The user shares the viewer with friends, whose viewers update
themselves; they should only ever install builds the release workflow made.

## Decision (user's choice)

**Our own signature (A), private key in a GitHub secret.** Free, automatic per release. Accepted limit: someone who
takes over the GitHub account could change the workflow and sign their own build. Not chosen: a Windows code-signing
certificate (B, costs money; would also remove SmartScreen warnings) — can be added later.

## Goals

- The release workflow signs the zip with an ECDSA P-256 / SHA-256 key and attaches `<zip>.sig` (base64 of the
  IEEE P1363 signature over the zip's bytes).
- The viewer has the public key(s) built in and **refuses** an update whose signature is missing or doesn't verify:
  banner/status text `This update is not signed by the AnotherViewer maintainer and was not installed.`, logged with
  details. The `.sha256` check stays as is.
- A tag release fails (nothing published) when the signing secret is missing. A manual dry run signs when the secret
  exists and skips signing otherwise.
- Key setup is one command for the maintainer: `AnotherViewer.Research keygen --out <file>` writes the private key
  (PKCS#8 PEM) to the file and prints the public key (SubjectPublicKeyInfo, base64) to paste into the code. The user
  stores the file as the secret `RELEASE_SIGNING_KEY` (`Get-Content -Raw <file> | gh secret set RELEASE_SIGNING_KEY`) and deletes the
  file. The private key is never committed, printed, logged, or read by an assistant.
- Several public keys can be listed (key rotation: add the new key one release before signing with it).

## Non-goals / anti-goals

- No signing of the exe files (Authenticode), no SmartScreen change.
- Never install an unsigned update "just this once"; no setting to turn the check off.
- No network call besides the existing GitHub release requests.

## Rollout

The first release with the check must itself be signed; viewers before it ignore `.sig` and update normally to it.
After that, only signed releases install. The installer from the zip (backlog 12) does not verify signatures — the
user chose the zip by hand.

## Left to the builder

Class names, where in the update flow the check sits (after download, before extraction), test key handling (tests
generate throwaway keys at runtime).
