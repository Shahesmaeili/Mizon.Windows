# Mizon for Windows listing

| Field | Value |
| --- | --- |
| Product | Mizon |
| Publisher | alish |
| Developer | Mizon contributors |
| Category | Music and entertainment |
| Project | [Mizon for Windows](https://github.com/Shahesmaeili/Mizon.Windows) |
| Support and feedback | [Public issue tracker](https://github.com/Shahesmaeili/Mizon.Windows/issues) |
| Version | [Windows package identity](../Package.appxmanifest) |

| Language | Installed display name | Short description |
| --- | --- | --- |
| English | Mizon (میزون) | Discover and play music, explore artists and music videos, and organize your playlists in Mizon for Windows. |
| فارسی | میزون (Mizon) | در میزون برای ویندوز موسیقی کشف و پخش کنید، با هنرمندان و موزیک‌ویدیوها آشنا شوید و پلی‌لیست‌هایتان را مرتب کنید. |

The MSIX display name includes both spellings so Windows can surface the
installed application by name in either language. The application manifest
schema has no general-purpose keyword field for ranking the local Start
application result. Windows chooses ranking and when to refresh its index.
[Manifest display properties](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/uapmanifestschema/element-uap-visualelements)

Use the following keywords in the Microsoft Store listing for each language.
The same values are included in assembly metadata for package tooling.
[Microsoft Store keyword guidance](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/add-additional-information)

| Language | Keywords |
| --- | --- |
| English | Mizon, music player, music videos, artists, playlists, lyrics, music discovery |
| فارسی | میزون، پخش موسیقی، موزیک ویدیو، هنرمندان، پلی‌لیست، متن آهنگ، کشف موسیقی |

Partner Center owns the published listing and its keywords, category and
support URL. Add a verified privacy-policy URL before a Store submission.
The existing Windows Search provider continues to surface Mizon content using
its own independently registered integration.

## Versioning

Run `Tools/Release/Bump-WindowsVersion.ps1` from the client checkout for each
delivered Windows change. `-Part Minor` and `-Part Major` reset the lower
sections. The manifest version feeds the assembly version, file version and
informational version. Keep the final MSIX component at zero for packaging.
Windows settings and Mizon's version page read the installed package version.
[MSIX version rules](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/app-package-requirements)
