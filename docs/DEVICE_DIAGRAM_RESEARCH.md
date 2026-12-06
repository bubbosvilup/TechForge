# Documented device diagrams

## Current capability

The shared WPF topology loads validated, embedded JSON geometry profiles and selects a board profile only on exact manufacturer and model identity, ignoring casing and repeated whitespace. Family names, unknown manufacturers, similar suffixes and ambiguous matches do not qualify. There are no startup network requests. Unmatched models keep the explicitly illustrative logical view.

The first profile is ASUS ROG STRIX B560-A GAMING WIFI, researched from the [official E17906 manual](https://dlcdnets.asus.com/pub/ASUS/mb/LGA1200/ROG_STRIX_B560-A_GAMING_WIFI/E17906_ROG_STRIX_B560-A_GAMING_WIFI_UM_web.pdf), first edition January 2021, section 1.2, PDF page 14. The page was downloaded to temporary review storage and visually inspected. The shipped shapes are original, simplified vectors of documented positions, not a copy of the manual image. The PDF and rendered source page are not bundled or committed. PCB revision and the physical machine are not attested by model matching.

The left part of the drawing describes documented sockets, DIMM banks, connectors and expansion positions. The right part shows detected components and individual RAM modules with their original identities and selection behavior. It explicitly leaves physical occupancy unresolved. Neither DIMM0/1 firmware locators nor identical names prove A1/A2/B1/B2 assignments. GPU presence does not identify a PCIe slot, and NVMe presence does not identify M.2_1 or M.2_2. The diagram does not create observed components, measurements or health findings from the manual.

`DeviceLayoutProfile.Parse` rejects missing provenance, duplicate part IDs, unsupported source URI schemes and invalid/out-of-bounds geometry. Profiles are packaged resources, not remotely executable code, external XAML or an arbitrary filesystem loader. `DeviceLayoutCatalog` and the renderer are linked into both existing WPF hosts.

## Research capability to extend

This is the initial profile/rendering foundation. Runtime internet search, retrieval, cache and AI-assisted profile proposal/review are not implemented. Research is presently a development workflow:

1. Establish manufacturer, exact board/product model, reported revision and uncertainty from case-bound observations. Search only public model/revision information; do not send serials, customer content or full device exports to a search service.
2. Prefer the manufacturer's manual or service manual. Record source URL, edition and exact page; visually inspect orientation and model coverage. A product photo may corroborate geometry but does not establish hidden connectors or soldered components.
3. Create original normalized vector geometry. Preserve source distinctions and label simplification. Validate the JSON and visually review the resulting view at overview and zoom. Do not copy upstream images or distribution-restricted assets into the application.
4. Keep model geometry separate from acquired components and any technician-confirmed physical associations. A later correction must retain its case/message/photo/tool provenance and supersede the prior association rather than rewriting the original conversation.
5. Unknown, contradictory or incomplete evidence stays unresolved. Preserve the logical fallback rather than assigning a similar model's layout.

Future external lookup belongs to Hub under existing external-processing consent and provider policy. Workbench should receive validated profile data and provenance through the same paired case channel. There is no separate AI backend, general browser/shell command or automatic installation implied by a diagram proposal.

## Notebook interiors

A desktop board profile is not a notebook chassis profile. Notebook support needs the exact product, SKU/variant and relevant board revision, an explicit view (bottom cover removed, board component side or reverse), orientation to the physical front edge, and source coverage of each position. Batteries, cooling, SO-DIMMs versus soldered RAM, SSDs, wireless modules and cables require that model's service evidence. An absent observation does not establish an empty slot or a removable component.

The first original simplified notebook profile covers ThinkPad T14 Gen 5 Intel, public machine types 21ML/21MM, from the official [fourth-edition HMM](https://download.lenovo.com/pccbbs/mobiles_pdf/t14g5_t16g3_p14sg5_hmm_en.pdf), February 2026. PDF pages 5, 63–64, 88 and 112 were reviewed, including rendered connector, memory and cooling figures. Source SHA-256: `7896185480954F8F4095D8C72D366B8D28AB225ED3F30AEDDBFE42E615061419`. The original PDF and rendered figures remain outside source control. The view is from the removed bottom cover, hinges upward, USB-C ports right; geometry is approximate and battery/options vary. Exact Lenovo public SMBIOS model prefixes select the profile; AMD 21MC/21MD, T16 21MN/21MQ and a marketing name alone are rejected. No observed DIMM or SSD is assigned automatically to a physical connector. A product-family manual covering incompatible variants remains ambiguous until the applicable variant is established. Physical confirmation/photos remain separate evidence; the app must not silently transfer an association to another paired case or inventory identity.


## Public lookup

Hub now hosts a public reference catalogue and explicit manufacturer-PDF text retrieval. Workbench searches it over the existing authenticated connection. Search results and manual text do not generate or approve geometry automatically. Adding a profile still requires the visual and variant review described above. Public catalogue records are not a claim that thousands of interior diagrams have been reviewed.
