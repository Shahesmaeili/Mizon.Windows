# Track details insights

The native showcase switches between daily, monthly and yearly view buckets
via a focusable ComboBox. The chart renders one geometry and rescales it
responsively without recreating the series on resize. Its flyout lists the
exact counts. Comment and listening-pattern flyouts show aggregate comments,
plays and views from the same interval. The heart-rate card describes the
absence of measurements. It does not use any sensor or account data.

Each tile opens one native flyout by keyboard, mouse, touch or gamepad.
The active request is canceled on period changes and navigation. The API and
SDK share a freshness deadline to cover repeated visits. Track details MCP
control opens the four flyouts and selects the period, and its independent
read grant sees only the active track's bounded aggregates.
