# FrostStream and YT Zero feature comparison

Compared FrostStream `master` (`94db70e3`) with `feature/ytzero-features` (`56e6ec5d`) and [YT Zero at f788a39](https://github.com/Pelski/ytzero/tree/f788a39f70df32bd9033a3d3c6ca4a9c5e9e0942). This review uses the repository checklist with source spot checks. Individual rows were not all independently verified or tested at runtime.

**Added** records changes since master. A Yes beside an existing feature means the branch extended it. Partial indicates overlapping functionality or a different workflow. No means no match was identified in the reviewed sources. The Implem. column is reserved for manual tracking.

The [existing checklist](New_TODO_features_ytzero.md) supplies the feature IDs. BASE covers existing capabilities, AUTH covers sign-in options, and EXT covers additional integrations and infrastructure. UI rows track specific controls separately from the underlying features.


## Other features

Features marked Partial in the master column remain here because only related functionality was identified.

| ID | Feature | FrostStream master | Added in ytzero-features | YT Zero | Implem. |
| --- | --- | :---: | :---: | :---: | :---: |
| LIB-01 | Watch Later | ❌ | ✅ | Yes | - |
| LIB-02 | Scheduled watching | ❌ | ✅ | Yes | - |
| DSC-01 | Personalized inbox | ❌ | ✅ | Yes | - |
| DSC-02 | Configurable inbox age | ❌ | ✅ | Yes | - |
| DSC-03 | Hide watched videos | Partial | ✅ | Yes | - |
| DSC-04 | In-progress visibility preferences | Partial | ✅ | Yes | - |
| DSC-05 | Tag-based browsing | ❌ | ✅ | Yes | - |
| DSC-06 | Local personalized recommendations | Partial | ✅ | Yes | - |
| DSC-07 | Explainable recommendations | ❌ | ✅ | Yes | - |
| DSC-08 | Dedicated Shorts library | ❌ | ✅ | Yes | - |
| DSC-09 | Shorts visibility controls | ❌ | ✅ | Yes | - |
| DSC-10 | Channel-aware search suggestions | Partial | ✅ | Yes | - |
| DSC-11 | Alternative titles and thumbnails | ❌ | ✅ | Yes | - |
| DSC-12 | Creator and collaborator navigation | Partial | ✅ | Yes | - |
| PLY-01 | Session playback queue | ❌ | ✅ | Yes | - |
| PLY-02 | Play next | ❌ | ✅ | Partial | - |
| PLY-04 | Playback direction | Partial | ✅ | Yes | - |
| PLY-24 | Vertical Shorts player | ❌ | ✅ | Yes | - |
| ARC-01 | Visual download rule builder | Partial | ✅ | Yes | - |
| ARC-02 | Download rule preview | ❌ | ✅ | Yes | - |
| ARC-03 | Required and excluded phrases | Partial | ✅ | Yes | - |
| ARC-04 | Date-based download rules | Partial | ✅ | Yes | - |
| ARC-05 | Channel-specific calendar schedules | Partial | ✅ | Yes | - |
| ARC-06 | Download deletion suppression | Partial | ✅ | Yes | - |
| ARC-07 | Removed media management | ❌ | ✅ | Yes | - |
| ARC-08 | Configurable retention policies | ❌ | ✅ | Yes | - |
| ARC-09 | Storage capacity policies | ❌ | ✅ | Yes | - |
| ARC-10 | Protected media | ❌ | ✅ | Yes | - |
| ARC-11 | Subtitle-only retrieval | Partial | ✅ | Yes | - |
| ARC-16 | Adaptive creator checks | Partial | ✅ | Yes | - |
| STA-01 | Personal viewing dashboard | Partial | ✅ | Yes | - |
| STA-02 | Actual time spent watching | Partial | ✅ | Yes | - |
| STA-03 | Viewing activity heatmap by weekday and hour | ❌ | ✅ | Yes | - |
| STA-04 | Most-watched channels | Partial | ✅ | Yes | - |
| STA-05 | Most-watched videos | Partial | ✅ | Yes | - |
| STA-06 | Most-watched personal tags | ❌ | ✅ | Yes | - |
| STA-07 | Viewing duration distribution | ❌ | ✅ | Yes | - |
| STA-08 | Video completion rates | Partial | ✅ | Yes | - |
| STA-09 | Subscription engagement percentage | ❌ | ✅ | Yes | - |
| STA-10 | Followed channels rarely watched | ❌ | ✅ | Yes | - |
| STA-11 | Scheduled viewing completion rate | ❌ | ✅ | Yes | - |
| STA-12 | Time saved through SponsorBlock | ❌ | ✅ | Yes | - |
| STA-13 | Viewing trends over time | Partial | ✅ | Yes | - |
| STA-14 | Combined and individual user statistics | Partial | ✅ | Yes | - |
| USR-01 | Public video sharing | ❌ | ✅ | Yes | - |
| USR-02 | Public playlist sharing | ❌ | ✅ | Yes | - |
| USR-03 | Public link management | ❌ | ✅ | Yes | - |
| USR-04 | Watch Together | ❌ | ✅ | Yes | - |
| USR-05 | Watch Together chat | ❌ | ✅ | Yes | - |
| USR-06 | Child profiles | Partial | ✅ | Yes | - |
| USR-07 | Daily viewing limits | ❌ | ✅ | Yes | - |
| USR-08 | Parental extension requests | ❌ | ✅ | Yes | - |
| USR-09 | Household settings PIN | ❌ | ✅ | Yes | - |
| USR-10 | Active household viewing panel | ❌ | ✅ | Yes | - |
| USR-11 | Personal interface localization | ❌ | ✅ | Yes | - |
| USR-12 | Internal video recommendations | ❌ | ✅ | Yes | - |
| ADM-01 | In-app notification center | ❌ | ✅ | Yes | - |
| ADM-02 | Notification deep links | ❌ | ✅ | Yes | - |
| ADM-03 | Unread notification count | ❌ | ✅ | Yes | - |
| ADM-04 | Application log viewer | ❌ | ✅ | Yes | - |
| ADM-05 | Application update checker | ❌ | ✅ | Yes | - |
| ADM-06 | Integrated changelog | ❌ | ✅ | Yes | - |
| ADM-07 | Cluster health overview | Partial | ✅ | Yes | - |
| ADM-09 | User preference export/import | ❌ | ✅ | Yes | - |
| ADM-10 | Initial onboarding experience | ❌ | ✅ | Yes | - |
| UI-01 | Reorderable sidebar | ❌ | ✅ | Yes | - |
| UI-02 | Hideable navigation entries | ❌ | ✅ | Yes | - |
| UI-03 | Favorite channels in sidebar | ❌ | ✅ | Partial | - |
| UI-04 | Collapsible navigation groups | ❌ | ✅ | Partial | - |
| UI-05 | Configurable card density | ❌ | ✅ | Yes | - |
| UI-06 | Configurable watched appearance | ❌ | ✅ | Yes | - |
| UI-09 | Thumbnail hover actions | Partial | ✅ | Yes | - |
| UI-10 | Local thumbnail video previews (hover) | ❌ | ✅ | Yes | - |
| UI-11 | Quick playlist picker | Partial | ✅ | Yes | - |
| UI-12 | Inline tag picker | ❌ | ✅ | Yes | - |
| UI-15 | Consistent watched indicators | Partial | ✅ | Yes | - |
| UI-17 | Action feedback | Partial | ✅ | Yes | - |
| UI-18 | Format-specific cards | ❌ | ✅ | Partial | - |
| UI-19 | Batch selection toolbar | Partial | ✅ | Yes | - |
| UI-20 | Horizontal tag filter bar | ❌ | ✅ | Yes | - |
| UI-21 | Visible active filters | Partial | ✅ | Yes | - |
| UI-22 | Quick watched-state filtering | Partial | ✅ | Yes | - |
| UI-23 | Quick content-type filtering | Partial | ✅ | Yes | - |
| UI-24 | Bulk action preview | ❌ | ✅ | Yes | - |
| UI-25 | Channel avatar strip | ❌ | ✅ | Yes | - |
| UI-26 | Date-grouped media sections | ❌ | ✅ | Yes | - |
| UI-27 | Actionable empty states | ❌ | ✅ | Yes | - |
| UI-28 | Context-sensitive restoration | ❌ | ✅ | Yes | - |
| UI-29 | Up Next overlay | ❌ | ✅ | Yes | - |
| UI-30 | Session queue drawer | ❌ | ✅ | Partial | - |
| UI-31 | Dedicated transcript panel | ❌ | ✅ | Yes | - |
| UI-32 | Dedicated bookmark panel | ❌ | ✅ | Yes | - |
| UI-33 | Audio/video mode switch | ❌ | ✅ | Yes | - |
| UI-34 | Chapter timeline markers | Partial | ✅ | Yes | - |
| UI-35 | SponsorBlock timeline visualization | ❌ | ✅ | Yes | - |
| UI-39 | Timestamp sharing dialog | Partial | ✅ | Yes | - |
| UI-42 | Dedicated playback preferences page | ❌ | ✅ | Partial | - |
| UI-43 | Dedicated subtitle preferences page | ❌ | ✅ | Partial | - |
| UI-44 | Dedicated navigation customization page | ❌ | ✅ | Partial | - |
| UI-46 | Visual rules editor | ❌ | ✅ | Yes | - |
| UI-47 | Rule matching preview with counts | ❌ | ✅ | Yes | - |
| UI-48 | Header notification dropdown | ❌ | Partial | ✅ | - |
| UI-49 | Integrated release notes viewer | ❌ | ✅ | Yes | - |
| UI-50 | Live log viewer with pause and auto-scroll | ❌ | Partial | ✅ | - |
| UI-52 | Permission-aware settings visibility | Partial | ✅ | Yes | - |


## ===============================================================

## Implemented YTZero Features

| ID | Feature | FrostStream master | Added in ytzero-features | YT Zero | Implem. |
| --- | --- | :---: | :---: | :---: | :---: |
| AUTH-01 | Open access without login | ❌ | ✅ | Yes | ✅ |
| AUTH-02 | Shared household login with profile selection | ❌ | ✅ | Yes | ✅ |
| AUTH-03 | Separate login for each household profile | ❌ | ✅ | Yes | ✅ |
| AUTH-05 | Trusted proxy header sign-in | ❌ | ✅ | Yes | ✅ |
| AUTH-06 | Passkey sign-in | ❌ | ✅ | Yes | ✅ |
| LIB-03 | Personal video tags | ❌ | ✅ | Yes | ✅ |
| LIB-04 | Personal channel tags | ❌ | ✅ | Yes | ✅ |
| LIB-05 | Inherited tags | ❌ | ✅ | Yes | ✅ |
| LIB-06 | Bulk tagging | ❌ | ✅ | Yes | ✅ |
| LIB-07 | Automatic tagging rules | ❌ | ✅ | Yes | ✅ |
| LIB-08 | Smart playlists | Partial | ✅ | Partial | ✅ |
| LIB-09 | Pin videos | ❌ | ✅ | Yes | ✅ |
| LIB-10 | Dismissed videos | ❌ | ✅ | Yes | ✅ |
| LIB-11 | Restore dismissed videos | ❌ | ✅ | Yes | ✅ |
| LIB-12 | Bulk library cleanup | Partial | ✅ | Yes | ✅ |
| LIB-14 | Custom playlist icons | Partial | ✅ | Yes | ✅ |
| LIB-15 | Timestamped bookmarks | Partial | ✅ | Yes | ✅ |
| LIB-16 | Central bookmark library | ❌ | ✅ | Yes | ✅ |
| LIB-17 | Personal visibility rules | ❌ | ✅ | Yes | ✅ |
| LIB-18 | Personal channel subscriptions | Partial | ✅ | Yes | ✅ |
| PLY-05 | Up Next countdown | Partial | ✅ | Yes | ✅ |
| PLY-06 | Confirm before continuing | Partial | ✅ | Yes | ✅ |
| PLY-12 | SponsorBlock playback integration | Partial | ✅ | Yes | ✅ |
| PLY-13 | Timeline segment markers | Partial | ✅ | Yes | ✅ |
| PLY-14 | Audio-only playback mode | ❌ | ✅ | Yes | ✅ |
| PLY-18 | Transcript viewer | Partial | ✅ | Yes | ✅/Not checked |
| PLY-19 | Preferred subtitle language | Partial | ✅ | Yes | ✅ |
| PLY-20 | Preferred audio language | Partial | ✅ | Yes | ✅ |
| PLY-21 | Subtitle appearance preferences | Partial | ✅ | Yes | ✅ |
| PLY-25 | Timestamp sharing controls | Partial | ✅ | Yes | ✅ |
| PLY-26 | Private viewing mode | ❌ | ✅ | Yes | ✅ |


## Features present in FrostStream master

| ID | Feature | FrostStream master | Added in ytzero-features | YT Zero | Implem. |
| --- | --- | :---: | :---: | :---: | :---: |
| BASE-01 | Watch history | Yes | No | Yes | - |
| BASE-02 | Resume playback | Yes | No | Yes | - |
| BASE-03 | Continue Watching | Yes | No | Yes | - |
| BASE-04 | Mark watched/unwatched | Yes | No | Yes | - |
| BASE-05 | Liked videos | Yes | No | Yes | - |
| BASE-06 | Personal playlists | Yes | No | Yes | - |
| BASE-07 | Playlist ordering | Yes | No | Yes | - |
| BASE-08 | Personal notes | Yes | No | No | - |
| BASE-09 | Chapter navigation | Yes | No | Yes | - |
| BASE-10 | Subtitle playback | Yes | No | Yes | - |
| BASE-11 | Subtitle searching | Yes | No | No | - |
| BASE-12 | Comment searching | Yes | No | No | - |
| BASE-13 | Advanced search builder | Yes | No | No | - |
| BASE-14 | Similar media search | Yes | No | No | - |
| BASE-15 | Search suggestions | Yes | No | Yes | - |
| BASE-16 | Theater-style viewing | Yes | No | Yes | - |
| BASE-17 | Autoplay | Yes | No | Yes | - |
| BASE-18 | Repeat and shuffle | Yes | No | Partial | - |
| BASE-19 | Archived chat replay | Yes | No | Partial | - |
| BASE-20 | Creator monitoring | Yes | No | Yes | - |
| BASE-21 | Incremental and full creator scans | Yes | No | Partial | - |
| BASE-22 | Download configurations | Yes | No | Yes | - |
| BASE-23 | Download scheduling | Yes | No | Yes | - |
| BASE-24 | Download and encoding queues | Yes | No | Partial | - |
| BASE-25 | Local media import | Yes | No | Yes | - |
| BASE-26 | Notification providers | Yes | No | No | - |
| BASE-27 | Media-tool updates | Yes | No | Partial | - |
| BASE-28 | Administrative statistics | Yes | No | Partial | - |
| BASE-29 | Themes and custom CSS | Yes | No | Partial | - |
| BASE-30 | Backup and recovery infrastructure | Yes | No | Yes | - |
| BASE-31 | Multi-user access controls | Yes | No | Yes | - |
| AUTH-04 | OpenID Connect sign-in | Yes | Yes | Yes | - |
| EXT-13 | Playlist-wide downloads | Yes | No | Yes | - |
| EXT-14 | Distributed worker queues with NATS | Yes | No | No | - |
| EXT-15 | Full-text search with Lucene or Typesense | Yes | No | No | - |
| EXT-16 | SQLite and PostgreSQL deployment options | Yes | No | Yes | - |
| EXT-17 | Local media transcoding jobs | Yes | No | No | - |
| EXT-18 | Administrative access control with OpenFGA | Yes | No | No | - |

## How to read the differences

- The [watch page](src/Frontend/src/routes/watch/%5BmediaGuid%5D/+page.svelte) supports switching to audio. Playback rate controls alone do not establish saved global defaults, per-channel overrides or custom speed lists (PLY-07–09).
- The [system page](src/Frontend/src/routes/admin/system/+page.svelte) displays release notes and can pause log updates. Automatic scrolling was unconfirmed. The [notification inbox](src/Frontend/src/lib/components/Inbox.svelte) opens a dialog from the header.

Additional references include the [FrostStream architecture](README.md), [authentication settings](src/Frontend/src/routes/admin/authentication/+page.svelte), [YT Zero feature guide](https://github.com/Pelski/ytzero/blob/f788a39/wiki/Features.md), [settings](https://github.com/Pelski/ytzero/blob/f788a39/wiki/Settings.md) and [interface strings](https://github.com/Pelski/ytzero/blob/f788a39/ui/src/i18n/locales/en.ts).