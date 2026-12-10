# Privacy

Substrate is a fan-made mining helper for Star Citizen. It reads your screen and the game's own log file, and
it does not read or change the game's memory. Most of what it does stays on your PC.

## What stays on your PC

Your settings, refinery orders, career, stats and screenshots of the scan panels all stay in
`%LOCALAPPDATA%\MiningOverlay`. Nothing there is sent anywhere unless you turn on one of the features below.

## What can leave your PC

**Anonymous stats (on by default).** About once an hour and on close, Substrate sends a short summary under a random ID
made on your PC. It is described in the README under "Sharing stats". It has no player name, chat, coordinates, exact
times, file paths or Windows user name. You can turn it off in Settings, or make a new ID.

**Reader cut-outs (on by default).** Cut-outs of the scan panels, pings and refinery terminals that the reader could not
read are sent so the reader can learn from them. Untick "Send mining data to the developer" on the Scan page to stop.

**Discord sign-in (off unless you choose it).** Signing in keeps your Discord name, display name, ID and profile picture,
and a copy of your career, on the developer's Cloudflare storage under your account. The Discord access token itself is
not stored; only a hash of it is. Signing out keeps the online copy. "Unlink and delete online data" in Settings removes it.

**Discord profile card (on by default, sends nothing to us).** While the game runs, the card shows on your Discord
profile through the Discord app on your PC. It does not reach the developer.

**Prices and updates.** Price data comes from UEX, and updates from GitHub. Those services see your IP address, as they do
for any web request.

## Where data is kept

Summaries and Discord account data are stored by Cloudflare, a US company, so they may be processed outside your
country. Only the developer can read them. Summaries are kept for up to one year.

## Your choices

- Turn off anonymous stats, the reader cut-outs and the profile card in Settings.
- Unlink and delete online data in Settings > Discord.
- To have your stats deleted, send the developer the random ID shown in Settings.

## Contact

Open an issue on the project's GitHub repository.
