# Mobile server responsiveness regression

Compile the actual Android `LocalServer`, `MobileApi` and shared engine on .NET 10.
Only Android logging and the JNI/Python boundary are replaced. The latter waits
500ms to model a slow exchange status read. The server starts on a dedicated UI
synchronization context, as it does in `MainActivity`.

Provide an isolated root with `data/master_vault` from the clean seed and a `site`
directory. Run with `-p:LocalDependencyDirectory=<tested published DLL folder>`.
The program requests the first vault page, then a slow exchange status together
with a UI callback and concurrent health read. `--expect-blocked` reproduces the
old behavior; default mode requires a responsive UI and independent health read.
`-p:ServerSource=<old LocalServer.cs>` selects a saved baseline source.

This is a synchronization-context regression, not an Android device or actual
Switch exchange test. It does not start trades or alter queues.

`--selftest` additionally calls the real fixed-sample diagnostics endpoint, checks
that all samples pass and every file under the isolated root retains its name and
SHA256, then verifies a busy engine immediately returns 409. Provide the complete
packaged site (including both library manifests/files) for this mode.

`verify-ui.cjs` loads `android/mobile-ui.js` and the actual site with isolated API
responses. It covers navigation, diagnostics pass/failure/busy rendering and the
previous polling regression. It does not emulate Android system gestures.

`--startup` uses a new, nonexistent isolated root and the current Generated
archives. It compares complete extraction against shell-first installation,
checks exact installed bytes, interrupted retries, personal file preservation,
legacy stamps, unchanged warm resources, API readiness, static ETag cache
behavior, and stable-port reuse/occupied-port fallback. This is a Windows
filesystem benchmark, not Android launch timing. Normal server mode also checks
the 304 response over the real TCP/HTTP adapter.
