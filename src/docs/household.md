# Sharing and household controls

Open **Sharing & household** in the navigation or use **Share, recommend or watch together** under a video. Full uses accounts that have signed in to FrostStream. The management bundle grants household administration. Media permissions govern playback, rooms and recommendations. Lite starts with one owner. Add [profiles](authentication.md) to distinguish household members and room hosts. Each profile appears here after first use.

## Public links

Public sharing starts disabled. A manager can enable it and select one archived video or a personal playlist they own. Playlist links capture up to 100 entries in order. Later playlist edits do not change the snapshot. The link grants no editing rights.

Set an expiration between one minute and one year and select playback, file download or both. A password is optional. Copy the link when it appears. FrostStream stores a digest and cannot redisplay the original link. Send the password separately.

The viewer opens the link without a FrostStream account. A browser ticket lasts one hour. Reopen the link to renew access. Every new media request checks the link and its permissions again. Revoking a link prevents future requests. Disabling sharing suspends all links and enabling it restores unexpired links. To permanently withdraw a link, revoke it.

Playback streams the original file, so browser codec support matters. Disabling downloads removes the file attachment option. Viewers can still copy bytes they receive. Revocation cannot recall data already delivered. Keep installations using **None** on a trusted network. Anyone who can reach the normal interface can select the administrator.

## Watch Together and recommendations

Start a room and send its invitation URL to other authorized users. Each browser plays its own copy from the server. The host controls play, pause, speed and seeking. Guests check the room every 1.5 seconds and correct drift above one second. Some browsers require a click before playback. Each viewer can set local volume and select archived captions.

A room supports 30 active accounts. Its separate chat shows up to 75 messages. Closing the room deletes its state. A room becomes inaccessible after 24 hours without a playback update. To recommend a video, ask the recipient for the account ID displayed on their sharing page. They can dismiss messages from their private inbox. Recommendations do not grant media access.

## Household settings

Use **Edit profile** for a different account. A child profile sees a simplified player and only the approved videos permitted by their existing media policy. Enter watch URLs or media GUIDs, one per line. An empty list allows no videos. Refresh an existing browser session to update navigation after a profile change.

Daily limits reset at midnight UTC. Zero means unlimited. The player reserves up to 12 seconds at a time and refreshes while playing. Pausing returns unused time. A disconnected player can leave up to one slice charged. These controls govern FrostStream playback and cannot control files already saved or buffered on a device. Children can request up to 120 additional minutes. A manager can approve or decline under **Viewing now**. Extra time expires at the daily reset.

The panel refreshes every ten seconds. Standard accounts in private viewing mode omit their session reports. Child allowances always apply. A 6–12 digit household PIN optionally locks household administration and child preferences. Unlocking lasts five minutes on that browser for that account and does not grant new permissions.

Choose English, Spanish or French under **Appearance** or **Sharing & household**. The preference follows the account. Navigation and common library, settings and sharing labels use translations. Some detailed forms and messages remain in English.
