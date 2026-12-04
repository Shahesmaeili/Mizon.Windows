# Wear-aware ANC in the playback picker

2026-12-04 · Windows UI and audio view model · Codex · `codex/anc-wear-gate-dec4` from `2ac05ce`. Requires the Samsung protocol checks in `5c9cb81`.

The picker evaluates the selected earbud status using the same model-specific policy as the command transport. The ANC toggle displays a localized wearing or waiting hint, remains focusable while disabled, and reports its status to Narrator. An unworn headset can still receive an explicit off command. Picker dismissal without an active spatial session, watch loss and changing output discard old placement. Charge, case and the last confirmed mode keep their own lifetimes. After a command, the UI consumes the complete returned snapshot so wearing changes during Bluetooth handover take effect immediately.

The .NET 11 Release OutputVolume suite exercised the real view model and a synthetic Buds3 command transport. Cases included both buds out, missing and expired wear data, one bud with each possible preference, both buds worn, removal during a command, duplicate activation, cancellation and switching outputs. XAML and Persian and English resources were parsed. These checks do not actuate a physical headset or run Narrator. Full app build, scoped MCP wire checks and publication are covered by the integration owner.
