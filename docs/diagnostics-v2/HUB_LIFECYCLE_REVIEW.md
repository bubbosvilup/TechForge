# Hub lifecycle review

The reported intermittent failure occurred during the first pairing POST in `StopCancelsWebWorkAndInvalidatesSessionsAndGrants`. It occurred before that test called `StopAsync`. The user subsequently observed six isolated passes. The reported exceptions alone do not identify a root cause.

The fixture awaits Kestrel startup before creating HTTP clients. Each fixture uses an isolated repository and its own session service. The helper selects a loopback port by briefly binding a TCP socket, releases that socket and starts Kestrel on the selected port. That is a port-selection race, although typical contention would fail startup rather than the observed HTTP POST. The restarted-server assertions deliberately reuse clients to verify that previous cookies are rejected.

Shutdown cancels Hub-owned work, invalidates sessions and grants, stops and disposes Kestrel, and disposes its lifetime resources. No causal link to the original pairing error was established. Keep the existing shutdown assertions. No retries, sleeps, exception suppression or production lifecycle changes were introduced for this investigation.

The original shutdown test passed during the D06.1 runs. A three-run comparison recorded pairing transport errors with the same exception chain in `RealtimeSubscriptionAndDeliveryAreCaseScopedAndRevocable`, `ReviewPrivacyAndCancellationAreEnforcedThroughWeb`, `RevocationCancelsAnInProgressWebInference`, `RevocationAndDisconnectImmediatelyRejectSubsequentRequests` and `InvalidUploadsAreRejectedAndOriginalImageUploadIsIdempotent`. Each failed at the common pairing helper before its scenario-specific assertion. That broadens the observed failure to initial HTTP transport. Neither the port-selection gap nor any particular shutdown or runtime interaction has been established as the cause.

A separate Release build from a clean archive of `d4a2f5f` reproduced the same pairing I/O error in the upload test. The reproduction establishes that the failure exists at the starting checkpoint. It does not isolate a cause or exclude other contributors. The baseline also reproduced the Windows DPAPI profile-context failure.

D06.1 completion preserved independent HTTP handler ownership per test client and awaited host disposal. Pairing retains the same single HTTP POST and cancellation path. The current-user protection call is unchanged. The exception continues to point to a profile-context limitation and also occurred at the archived baseline. No credential protection fallback or pairing retry was added.
