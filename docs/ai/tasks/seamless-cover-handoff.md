# Track cover arrival

The connected animation targets the rounded artwork itself. Its preview
and the decoded track artwork share the same corner radius; the rounded
surface is also used to capture a normal cover for return navigation.

A cached or normally decoded cover fades its shadow on the same timing
as the image reveal. A connected preview fades in the shadow when it
lands, keeping it alive through the decoded-image handoff. The cover
slot stays transparent until the cover arrives, and reduced motion
uses the final opacity directly.
