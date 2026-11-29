# Mood picker preview sheet

The sheet is derived from the same Telegram rest-frame previews as the server
catalog. The Windows picker uses Unicode sequences as lookup keys. Account
state, catalog availability, media IDs and saving still come from the Mizon API.

Source catalog: telemoji commit 4f45fca016c71de9d2a9e15c07ae1fe3d8327a28.
See the [server asset README](https://github.com/Shahesmaeili/Mizon.Server.API/tree/main/Mizon.Server.API/App_Data/MoodEmojis)
for upstream attribution and artwork licensing. Packaging the images does not
change their licensing terms.

To regenerate, run the Windows PowerShell script at
Tools/MoodEmojiAtlas/Build-Atlas.ps1 with -MoodAssetDirectory pointing to the
server App_Data/MoodEmojis directory. The script packs the existing PNGs and
does not download or execute upstream code.
