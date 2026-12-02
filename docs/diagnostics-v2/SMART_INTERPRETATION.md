# SMART interpretation review

Research date: 2026-12-02. Automated results are synthetic; no additional real storage reads or elevated operations were performed during this work.

## Sources and licensing boundary

The existing CrystalDiskInfo revision is retained: [`cabe686f0b09a8d0a777a24b410c0041630010ad`](https://github.com/hiyohiyo/CrystalDiskInfo/tree/cabe686f0b09a8d0a777a24b410c0041630010ad). Reviewed `AtaSmart.cpp` (`FillSmartData`, `GetTimeUnitType`, `CheckDiskStatus`, model/vendor SSD dispatch) and `Language/English.lang` `[Smart]`/vendor sections. `AtaSmart.cpp` identifies MIT licensing; the existing exact upstream license is retained under `upstream/CrystalDiskInfo-LICENSE.txt`. TechForge independently implements a narrow interpretation profile; it does not incorporate CDI acquisition code, assets, binary or transport DLLs. Attribution is retained in each derived field's source, the rules metadata and this document. This review is not a general distribution/legal clearance.

Reviewed smartmontools at [`9f83095a631ff71df44f8065c7a4a00134d3d404`](https://github.com/smartmontools/smartmontools/tree/9f83095a631ff71df44f8065c7a4a00134d3d404): `smartmontools/drivedb.h`, `smartmontools/atacmds.cpp` raw format/temperature handling and `COPYING`. Source/database headers identify GPL-2.0-or-later; COPYING contains GPL v2. No GPL source, database entries, regular expressions, decoder or drive-family table is copied, translated or embedded. Model matching is independently restricted to the owner-supplied exact model/firmware. Future incorporation requires a separate compatible-distribution assessment and explicit owner approval for any required licensing decision.

Primary research links:

- [CDI FillSmartData and other ATA logic](https://github.com/hiyohiyo/CrystalDiskInfo/blob/cabe686f0b09a8d0a777a24b410c0041630010ad/AtaSmart.cpp)
- [CDI attribute naming and vendor differences](https://github.com/hiyohiyo/CrystalDiskInfo/blob/cabe686f0b09a8d0a777a24b410c0041630010ad/Language/English.lang)
- [smartmontools database license and rules](https://github.com/smartmontools/smartmontools/blob/9f83095a631ff71df44f8065c7a4a00134d3d404/smartmontools/drivedb.h)
- [smartmontools decoding/license](https://github.com/smartmontools/smartmontools/blob/9f83095a631ff71df44f8065c7a4a00134d3d404/smartmontools/atacmds.cpp)
- [Microsoft disk/counter association](https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-disktostoragereliabilitycounter)
- [Microsoft memory properties and configured MHz](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-physicalmemory)

## Structured, deliberately narrow profile

`AtaInterpretationRule` records protocol, vendor, exact model, firmware, attribute, byte layout, unit, source and health policy. `AtaModelInterpreter` applies only after checksum-valid ATA parsing and IDENTIFY, with rotational media established by IDENTIFY word 217, exact model `HGST HTS721010A9E630` and firmware `JB0OA3J0` (case-insensitive, trimmed). A different firmware/model/SSD does not receive these conversions. This is cross-checking against the pinned upstream interpretation, not manufacturer certification or confirmation of every firmware behavior.

| Attribute | Implemented interpretation | Limits and basis |
| --- | --- | --- |
| C2 | Current temperature = raw byte 0, 1..99 Celsius | CDI FillSmartData common non-Samsung branch, same plausibility range; bytes 1..5 retained without meanings |
| 09 | Power-on hours, little-endian bytes 0..3 | CDI FillSmartData plus GetTimeUnitType default hours for this model; upper two bytes must be zero, otherwise unavailable |
| 0C | Power cycles, little-endian bytes 0..3 | CDI FillSmartData; upper two bytes must be zero; historical observation only |
| 05 | Reallocated sector indicator, low little-endian word | CDI HDD CheckDiskStatus low-word evidence; sentinel first four FF bytes unavailable; remaining bytes not interpreted |
| C5 | Pending sector indicator, low little-endian word | Same scope; nonzero yields attention and data-preservation guidance |
| C6 | Uncorrectable sector indicator, low little-endian word | Same scope; nonzero yields attention, not an invented critical diagnosis |
| C1 | No numeric semantic conversion | CDI names it load/unload cycle count; a model-specific raw count layout has not been validated from acceptable sources |
| C4 | No numeric semantic conversion | CDI names reallocation events; no unsupported raw-unit conversion or historical-event health rule |
| C7 | No numeric semantic conversion | CDI names CRC communication errors; not treated as media failure or automatically critical |
| Other IDs / SSD wear | Original evidence only | CDI vendor-specific SSD wear dispatch demonstrates why a generic percentage is unsafe; no generic ATA wear percentage added |

The synthetic HGST regression sector includes the supplied patterns C1 `6F850A000000`, C2 `150008002C00`, C4/C5/C6/C7 `000000000000`, with generated sector metadata and valid checksum. C2 produces 21 Celsius through byte decoding, not a hardcoded result. Min=8/max=44 remains a plausible hypothesis: no model-specific evidence sufficient for implementation was established. Those bytes remain intact. Raw unsigned decimal is always a byte representation, never automatically a count. Parser output retains raw hex, current/worst/threshold, flags and acquisition source unchanged; derived `StorageField`s are additive.

## Health coverage

Windows health, original ATA thresholds, interpreted fields and TechForge findings remain separate. Windows Healthy and successful acquisition do not establish comprehensive health. Normalized threshold failures retain the previous flags-based severity policy. A supported HDD may receive `Good` only within the explicitly limited indicator scope when all 05/C5/C6 fields are present and zero and each relevant attribute has positive normalized current and a reported threshold entry; unrelated unknown attributes do not prevent that limited classification. A partial screenshot lacking 05 cannot qualify. Any validated nonzero media indicator yields attention and data preservation; no percentage is invented. NVMe requires the warning, media-error, endurance and spare/threshold fields for limited clear classification; temperature alone cannot establish health coverage. Its protocol-defined warning rules remain, with findings retained across subsequent reads. None of these rules tests performance, filesystem integrity or successful repair.

Previously detected attention/critical evidence persists within the current session across another acquisition and health analysis, retaining original execution references and an explicit historical label. Cancellation must not clear it. Re-enumeration intentionally renews session identities; durable case integration remains outside this milestone.

## Windows reliability and privileges

The original `MSFT_DiskToStorageReliabilityCounter` relationship is documented by Microsoft; its existence was not an implementation error. The observed machine failure cannot be diagnosed from the screenshot alone and has not been reproduced here. Correlation now requires exactly one nonempty provider counter relationship for the selected disk and rejects a counter shared by multiple disk objects. It never uses model names or coincident enumeration indexes. Multiple identical model names cannot establish identity. The existing fingerprint revalidation and native gates remain. Missing association, provider error and access denied stay distinguishable; technical exception details remain secondary. No USB/RAID/Storage Spaces/native passthrough fallback was added.

Primary ATA analysis in a standard process avoids the known denied direct operation, keeps Windows results and instructs the operator to close/save and manually select Windows `Run as administrator` for the diagnostic executable. An elevated process still needs exact local approval; normal Windows UAC remains the user's responsibility. Advanced explicit reads explain the same requirement before asking for local consent. Handles/allowlisted read commands are unchanged; there is no elevation broker, driver installation or background service.
