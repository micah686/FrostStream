<script lang="ts">
  import { translate } from '#lib/household.js';
  const t = (key:string)=>translate(page.data.preferences?.language,key);
  import { personalLibrary, scanLibrary } from '#lib/personalLibrary.svelte.js';
  import { playbackPreferences, preferredTrack, savePlaybackPreferences, sponsorAction, sponsorCategories, sponsorColor, timelineSegments } from '#lib/playbackPreferences.svelte.js';
  import { rememberedShorts, rememberShorts, shortsWatchUrl } from '#lib/shortsSession.js';
  import OrganizeVideo from '#lib/components/library/OrganizeVideo.svelte';
  import { browsingHidden, discovery, isShort, loadBranding, type Branding } from '#lib/discovery.svelte.js';
  import CreditLink from '#lib/components/discovery/CreditLink.svelte';
  import { requiresLogin } from '#lib/frontendAccess.js';
  import { page } from '$app/state';
  import { tick, untrack } from 'svelte';
  import { goto } from '$app/navigation';
  import { browser } from '$app/env';
  import {
    ChevronDown,
    ChevronUp,
    CircleAlert,
    CircleCheck,
    Ellipsis,
    Heart,
    ListMusic,
    Music2,
    Video,
    X,
    Pencil,
    Search,
    ThumbsDown,
    ThumbsUp
  } from '@lucide/svelte';
  import VideoJs10Player, { type PlaybackSnapshot, type TextTrackSource } from '#lib/components/players/VideoJs10Player.svelte';
  import CastDropdown from '#lib/components/players/CastDropdown.svelte';
  import SavedVideos from '#lib/components/SavedVideos.svelte';
  import MediaActions from '#lib/components/MediaActions.svelte';
  import SessionQueue from '#lib/components/watch/SessionQueue.svelte';
  import ShareTimestamp from '#lib/components/watch/ShareTimestamp.svelte';
  import TranscriptPanel from '#lib/components/watch/TranscriptPanel.svelte';
  import { dequeue, guidKey, viewing } from '#lib/viewing.svelte.js';
  import PlaylistPanel from '#lib/components/PlaylistPanel.svelte';
  import ChatReplayPanel from '#lib/components/chat/ChatReplayPanel.svelte';
  import TargetNotePanel from '#lib/components/TargetNotePanel.svelte';
  import WatchComment from '#lib/components/watch/WatchComment.svelte';
  import {
    getWatchState,
    markUnwatched,
    markWatched,
    updateWatchState,
    type WatchState
  } from '#lib/api/watchState.js';
  import { getLikeState, likeMedia, unlikeMedia, type MediaLikeState } from '#lib/api/mediaLikes.js';
  import { getMetadataVersions, type MetadataVersion } from '#lib/api/metadata.js';
  import { listCaptionTracks, type CaptionTrack } from '#lib/api/captions.js';
  import {
    accentFor,
    formatCount,
    formatDuration,
    formatRelativeDate,
    formatViews,
    initialsFor
  } from '#lib/media.js';

  interface Series {
    seriesName: string;
    seasonCount?: number | null;
    seasonNumber: number;
    seasonName?: string | null;
    episodeNumber: number;
    episodeName: string;
  }

  interface Music {
    albumTitle: string;
    albumType?: string | null;
    discNumber?: number | null;
    releaseYear?: number | null;
    trackTitle: string;
    trackNumber: number;
    composer?: string | null;
  }

  interface Detail {
    audioOnly?: boolean;
    mediaGuid: string;
    title: string;
    description?: string | null;
    videoWidth?: number | null;
    videoHeight?: number | null;
    thumbnailStoragePath?: string | null;
    durationSeconds?: number | null;
    releaseDate?: string | null;
    viewCount?: number | null;
    likeCount?: number | null;
    dislikeCount?: number | null;
    averageRating?: number | null;
    commentCount?: number | null;
    ageLimit?: number | null;
    wasLive: boolean;
    hasLiveChat?: boolean;
    availability?: string | null;
    location?: string | null;
    webpageUrl?: string | null;
    externalMediaId?: string | null;
    metadataScrapedAt: string;
    account: {
      accountId: number;
      platform?: string;
      accountName: string;
      accountHandle: string;
      followerCount?: number | null;
      isVerified: boolean;
    };
    tags: string[];
    categories: string[];
    genres: string[];
    cast: string[];
    artists: string[];
    albumArtists: string[];
    series?: Series | null;
    music?: Music | null;
    userNote?: string | null;
  }

  interface TechnicalStream {
    streamType: string;
    isPrimary: boolean;
    codecName: string;
    codecLongName: string;
    bitRate: number;
    bitDepth?: number | null;
    durationTicks: number;
    language?: string | null;
    video?: {
      width: number;
      height: number;
      avgFrameRate: number;
      hdrType: string;
      colorSpace: string;
      profile: string;
    } | null;
    audio?: {
      channels: number;
      channelLayout: string;
      sampleRateHz: number;
      profile: string;
    } | null;
  }

  interface Technical {
    mediaGuid: string;
    durationTicks: number;
    format?: {
      durationTicks: number;
      startTimeTicks: number;
      formatLongNames: string;
      streamCount: number;
      bitRate: number;
    } | null;
    streams: TechnicalStream[];
    chapters: { title: string; startTicks: number; endTicks: number }[];
  }

  interface Comment {
    commentId: string;
    parentCommentId?: string | null;
    text: string;
    commentTimestamp: string;
    likeCount?: number | null;
    dislikeCount?: number | null;
    isFavorited: boolean;
    isPinned: boolean;
    isUploader: boolean;
    account: {
      accountId: number;
      accountName: string;
      accountHandle: string;
      avatarStoragePath?: string | null;
    };
  }

  interface CommentNode extends Comment {
    replies: CommentNode[];
  }

  interface UpNextCard {
    mediaGuid: string;
    title: string;
    videoWidth?: number | null;
    videoHeight?: number | null;
    wasLive?: boolean;
    thumbnailStoragePath?: string | null;
    durationSeconds?: number | null;
    releaseDate?: string | null;
    viewCount?: number | null;
    description?: string | null;
    account: { accountName: string; accountId?: number; platform?: string };
  }

  interface MediaVersionOption {
    value: string;
    name: string;
  }

  let detail = $state<Detail | null>(null);
  let captionTracksAvailable = $state<CaptionTrack[]>([]);
  let loadError = $state<string | null>(null);
  let comments = $state<Comment[]>([]);
  let commentThreads = $derived.by(() => buildCommentThreads(comments));
  let commentTotal = $state(0);
  let commentsHaveMore = $state(false);
  let commentPage = $state(1);
  let upNext = $state<UpNextCard[]>([]);
  const visibleUpNext = $derived(upNext.filter((item) => !browsingHidden(item)).slice(0, 10));
  let descriptionExpanded = $state(false);
  let metaTab = $state<'details' | 'technical'>('details');
  let technical = $state<Technical | null>(null);
  let technicalError = $state<string | null>(null);
  let watchState = $state<WatchState | null>(null);
  let watchStateLoaded = $state(false);
  let watchedBusy = $state(false);
  let likeState = $state<MediaLikeState | null>(null);
  let likeStateLoaded = $state(false);
  let likeBusy = $state(false);
  // After a manual "mark unwatched", don't let the 95% rule silently re-complete
  // the video during this visit; a natural end still marks it watched.
  let suppressAutoComplete = false;
  let lastProgressSentAt = 0;
  let lastSentPosition = -1;
  // Live local playback position for the server cast menu's "start from current position".
  let livePosition = $state(0);
  const timeline = $derived(timelineSegments(technical?.chapters ?? []));
  const sponsorLegend = $derived([...new Set(timeline.flatMap(({ category }) =>
    category && sponsorAction(category) !== 'ignore' ? [category] : []))]);
  const upcomingCount = $derived(viewing.queue.filter(({ mediaGuid: id }) => guidKey(id) !== guidKey(mediaGuid)).length);
  let queueOpen = $state(false);
  let queueDrawer = $state<HTMLElement | null>(null);
  let queueTrigger = $state<HTMLButtonElement | null>(null);
  let queueClose = $state<HTMLButtonElement | null>(null);

  async function toggleQueue() {
    queueOpen = !queueOpen;
    await tick();
    if (queueOpen) queueClose?.focus();
    else queueTrigger?.focus();
  }

  function queueChanged() {
    if (!pendingNext) return;
    cancelNext();
    void offerNext(mediaGuid);
  }

  $effect(() => {
    if (!queueOpen) return;
    function onKey(event: KeyboardEvent) {
      if (event.key === 'Escape' && queueDrawer?.contains(document.activeElement)) {
        event.preventDefault();
        void toggleQueue();
      }
    }
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  });

  // Sidebar tab; chat is the default for live archives that have an ingested replay.
  let sidebarTab = $state<'chat' | 'upNext' | 'transcript'>('upNext');
  const chatAvailable = $derived(detail?.hasLiveChat === true);
  let focusMode = $state(false);
  let focusContainer = $state<HTMLElement | undefined>();
  let fullscreenTransitioning = false;
  // The chat/up-next sidebar sits beside the video column; its bottom shouldn't drop past the
  // action-button row (Mark watched / Cast / Save / Version), so its height is measured from
  // that row rather than guessed with a fixed viewport-relative height.
  let videoColumnEl = $state<HTMLElement | undefined>();
  let controlsRowEl = $state<HTMLDivElement | undefined>();
  let sidebarHeightPx = $state<number | null>(null);

  $effect(() => {
    if (!videoColumnEl || !controlsRowEl) {
      return;
    }
    const measure = () => {
      if (!videoColumnEl || !controlsRowEl) {
        return;
      }
      const height = controlsRowEl.getBoundingClientRect().bottom - videoColumnEl.getBoundingClientRect().top;
      sidebarHeightPx = height > 0 ? height : null;
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(videoColumnEl);
    observer.observe(controlsRowEl);
    return () => observer.disconnect();
  });
  // Chat leads for live archives, matching how viewers watch them; the choice is per-video, so
  // it resets when the detail for a new media item arrives.
  $effect(() => {
    sidebarTab = chatAvailable ? 'chat' : 'upNext';
    if (!chatAvailable) focusMode = false;
  });

  async function enterFocusMode() {
    if (!chatAvailable || focusMode || fullscreenTransitioning) return;
    fullscreenTransitioning = true;
    try {
      await resetFullscreenState();
      focusMode = true;
      sidebarTab = 'chat';
      await tick();
      try {
        await focusContainer?.requestFullscreen();
      } catch {
        // The layout still works as a viewport overlay when fullscreen is unavailable or denied.
      }
    } finally {
      fullscreenTransitioning = false;
    }
  }

  async function toggleFocusMode() {
    if (focusMode) {
      if (fullscreenTransitioning) return;
      fullscreenTransitioning = true;
      try {
        await resetFullscreenState();
      } finally {
        fullscreenTransitioning = false;
      }
      return;
    }
    await enterFocusMode();
  }

  async function exitFocusModeForPlayerFullscreen() {
    if (!focusMode || fullscreenTransitioning) return;
    fullscreenTransitioning = true;
    try {
      await resetFullscreenState();
    } finally {
      fullscreenTransitioning = false;
    }
  }

  /**
   * Fully releases whichever element currently owns browser fullscreen. Waiting for the actual
   * event (rather than only the API promise) avoids handing off while Video.js is still restoring
   * its skin, which can otherwise leave the next owner black or incorrectly styled.
   */
  async function resetFullscreenState() {
    if (document.fullscreenElement) {
      await new Promise<void>((resolve) => {
        const onFullscreenChange = () => {
          if (document.fullscreenElement) return;
          document.removeEventListener('fullscreenchange', onFullscreenChange);
          resolve();
        };
        document.addEventListener('fullscreenchange', onFullscreenChange);
        void document.exitFullscreen().catch(() => {
          document.removeEventListener('fullscreenchange', onFullscreenChange);
          resolve();
        });
      });
    }
    focusMode = false;
    await tick();
  }

  $effect(() => {
    const onFullscreenChange = () => {
      if (focusMode && document.fullscreenElement !== focusContainer) focusMode = false;
    };
    document.addEventListener('fullscreenchange', onFullscreenChange);
    return () => document.removeEventListener('fullscreenchange', onFullscreenChange);
  });
  let moreMenuOpen = $state(false);
  let noteMenuOpen = $state(false);
  let moreMenuContainer = $state<HTMLDivElement | null>(null);
  let versionMenuOpen = $state(false);
  let versionMenuContainer = $state<HTMLDivElement | null>(null);
  let selectedVersion = $state('');
  let versions = $state<MetadataVersion[]>([]);
  let versionsLoading = $state(false);
  // Each stored version lives in exactly one storage backend, so the storage keys are
  // derived from the version list; picking one plays that storage's copy.
  let storageMenuOpen = $state(false);
  let storageMenuContainer = $state<HTMLDivElement | null>(null);
  let selectedStorage = $state('');
  let streamChecking = $state(false);
  let streamError = $state<string | null>(null);
  let streamCheckSeq = 0;
  let hlsPreparing = $state(false);
  let hlsPlaybackUrl = $state<string | null>(null);
  let hlsResumePosition = $state<number | null>(null);
  let hlsResumePlaying = $state(false);
  let preparingPreferredAudio = $state(false);
  let nativeAudioSelection = $state<boolean | null>(null);
  let triedPreferredAudio = '';
  let hlsPrepareSeq = 0;
  let audioMode = $state(false);
  let audioPreparing = $state(false);
  let audioError = $state('');
  let audioRequest: AbortController | undefined;
  let modeResume = $state<PlaybackSnapshot | null>(null);
  let player = $state<ReturnType<typeof VideoJs10Player> | null>(null);
  const commentsPageSize = 100;

  // Playback modes persist across videos and sessions. Repeat wins over autoplay:
  // a looping video never fires "ended", so autoplay simply never triggers.
  const playbackModesKey = 'froststream:playback-modes';
  let autoplayEnabled = $state(false);
  let confirmNext = $state(false);
  let countdown = $state(5);
  let pendingNext = $state<{ url: string; guid: string; title: string; queued: boolean } | null>(null);
  let nextRequest = 0;
  const skippedNext = new Set<string>();
  let repeatEnabled = $state(false);
  let shuffleEnabled = $state(false);
  // Ordered guids of the active playlist (null = entry not downloaded yet), reported by PlaylistPanel.
  let playlistGuids = $state<(string | null)[]>([]);

  if (browser) {
    try {
      const saved = JSON.parse(localStorage.getItem(playbackModesKey) ?? '{}') as Record<string, unknown>;
      autoplayEnabled = saved.autoplay === true;
      confirmNext = saved.confirmNext === true;
      repeatEnabled = saved.repeat === true;
      shuffleEnabled = saved.shuffle === true;
    } catch {
      // Corrupt prefs fall back to everything off.
    }
  }

  $effect(() => {
    const prefs = JSON.stringify({
      autoplay: autoplayEnabled,
      confirmNext,
      repeat: repeatEnabled,
      shuffle: shuffleEnabled
    });
    if (browser) {
      try { localStorage.setItem(playbackModesKey, prefs); } catch { /* Storage is optional. */ }
    }
  });

  function toggleRepeat() {
    repeatEnabled = !repeatEnabled;
  }

  function toggleShuffle() {
    shuffleEnabled = !shuffleEnabled;
  }

  $effect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey) {
        return;
      }

      const target = event.target;

      if (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target instanceof HTMLElement && target.isContentEditable) {
        return;
      }

      const key = event.key.toLowerCase();
      if (key === 'r') {
        event.preventDefault();
        toggleRepeat();
      } else if (key === 's') {
        event.preventDefault();
        toggleShuffle();
      } else if (key === 't' && chatAvailable) {
        event.preventDefault();
        void toggleFocusMode();
      }
    };

    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  });

  $effect(() => {
    if (!moreMenuOpen) {
      noteMenuOpen = false;
      return;
    }
    const onPointerDown = (event: PointerEvent) => {
      if (moreMenuContainer && event.target instanceof Node && !moreMenuContainer.contains(event.target)) {
        moreMenuOpen = false;
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        moreMenuOpen = false;
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  });

  $effect(() => {
    if (!versionMenuOpen) {
      return;
    }
    const onPointerDown = (event: PointerEvent) => {
      if (versionMenuContainer && event.target instanceof Node && !versionMenuContainer.contains(event.target)) {
        versionMenuOpen = false;
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        versionMenuOpen = false;
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  });

  $effect(() => {
    if (!storageMenuOpen) {
      return;
    }
    const onPointerDown = (event: PointerEvent) => {
      if (storageMenuContainer && event.target instanceof Node && !storageMenuContainer.contains(event.target)) {
        storageMenuOpen = false;
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        storageMenuOpen = false;
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  });

  const mediaGuid = $derived(page.params.mediaGuid ?? '');
  const shortsMode = $derived(page.url.searchParams.get('shorts') === '1');
  let shortsList = $state<string[]>([]);
  let shortsError = $state('');
  $effect(() => {
    const current = mediaGuid;
    if (!shortsMode || !current || !personalLibrary.ready) return;
    const controller = new AbortController();
    const remembered = rememberedShorts(current);
    shortsList = remembered;
    shortsError = '';
    if (!remembered.length) {
      void scanLibrary(item => isShort(item) && (
        guidKey(item.mediaGuid) === guidKey(current) || !browsingHidden(item, 'shorts')), controller.signal)
        .then(items => {
          if (controller.signal.aborted) return;
          shortsList = items.map(item => item.mediaGuid);
          rememberShorts(shortsList);
        }).catch(() => {
          if (!controller.signal.aborted) shortsError = 'Could not load more Shorts.';
        });
    }
    return () => controller.abort();
  });

  function adjacentShort(direction: -1 | 1) {
    const index = shortsList.findIndex(id => guidKey(id) === guidKey(mediaGuid));
    const step = playbackPreferences.direction === 'reverse' ? -direction : direction;
    return index >= 0 ? shortsList[index + step] : undefined;
  }

  async function navigateShort(direction: -1 | 1) {
    const guid = adjacentShort(direction);
    if (guid) await goto(shortsWatchUrl(guid), { reset: false });
  }

  $effect(() => {
    if (!shortsMode) return;
    function onKey(event: KeyboardEvent) {
      if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey
          || (event.key !== 'ArrowUp' && event.key !== 'ArrowDown')) return;
      if (event.composedPath().some(node => node instanceof HTMLElement && (
        node.isContentEditable || node.matches('input, textarea, select, [role="slider"], [role="menu"]')))) return;
      const direction = event.key === 'ArrowDown' ? 1 : -1;
      if (!adjacentShort(direction)) return;
      event.preventDefault();
      void navigateShort(direction);
    }
    document.addEventListener('keydown', onKey, true);
    return () => document.removeEventListener('keydown', onKey, true);
  });
  // Playlist context: ?ulist= plays through a user playlist, ?list= through a
  // platform (downloaded provider) playlist. Only one panel is shown; ulist wins.
  const userListId = $derived(page.url.searchParams.get('ulist'));
  let playlistEntriesFor = $state<string | null>(null);
  const platformListId = $derived(page.url.searchParams.get('list'));
  const streamUrl = $derived.by(() => {
    const params = new URLSearchParams();
    if (selectedStorage) {
      params.set('storageKey', selectedStorage);
    }
    if (selectedVersion) {
      params.set('version', selectedVersion);
    }
    const query = params.toString();
    return `/api/media/watch/${mediaGuid}${query ? `?${query}` : ''}`;
  });
  const audioUrl = $derived(`${streamUrl}${streamUrl.includes('?') ? '&' : '?'}audio=true`);
  const canSwitchMode = $derived(detail && !detail.audioOnly &&
    (!technical?.streams?.length || technical.streams.some((stream) => stream.streamType === 'audio')));
  const playerUrl = $derived(audioMode ? audioUrl : hlsPlaybackUrl ?? streamUrl);
  const playerAutoplay = $derived(modeResume?.playing ??
    (hlsResumePlaying || shortsMode || autoplayEnabled || page.url.searchParams.get('queue') === '1'));

  const hlsManifestUrl = $derived.by(() => {
    const params = new URLSearchParams();
    if (selectedStorage) params.set('storageKey', selectedStorage);
    if (selectedVersion) params.set('sourceVersion', selectedVersion);
    const query = params.toString();
    return `/api/media/stream/${mediaGuid}/index.m3u8${query ? `?${query}` : ''}`;
  });
  // Distinct storage keys across all versions, newest version first.
  const storageOptions = $derived.by((): MediaVersionOption[] => {
    const seen = new Set<string>();
    const keys: string[] = [];
    for (const version of [...versions].sort((a, b) => b.versionNum - a.versionNum)) {
      if (version.storageKey && !seen.has(version.storageKey)) {
        seen.add(version.storageKey);
        keys.push(version.storageKey);
      }
    }
    return keys.map((key) => ({ value: key, name: key }));
  });
  // Versions available in the selected storage (or all when none is pinned), plus "Latest".
  const mediaVersionOptions = $derived.by((): MediaVersionOption[] => [
    { value: '', name: 'Latest' },
    ...[...versions]
      .filter((version) => !selectedStorage || version.storageKey === selectedStorage)
      .sort((a, b) => b.versionNum - a.versionNum)
      .map((version) => ({ value: String(version.versionNum), name: `Version ${version.versionNum}` }))
  ]);
  const selectedVersionLabel = $derived(
    mediaVersionOptions.find((option) => option.value === selectedVersion)?.name ?? 'Latest'
  );
  const selectedStorageLabel = $derived(selectedStorage || 'Default');
  const watched = $derived(watchState?.completed === true);
  const liked = $derived(likeState?.liked === true);
  // ?t= wins over the saved position; positions within the first 5s or last 5% are
  // treated as "start over" so a finished video doesn't resume at the outro.
  const startAtParam = $derived.by(() => {
    const raw = page.url.searchParams.get('t');
    const value = raw === null ? NaN : Number(raw);
    return raw?.trim() && Number.isFinite(value) && value >= 0 ? value : null;
  });
  const resumeTime = $derived.by(() => {
    if (startAtParam !== null) {
      return startAtParam;
    }
    const state = watchState;
    if (viewing.privateMode || !state || state.completed || !state.positionSeconds || state.positionSeconds < 5) {
      return null;
    }
    if (state.durationSeconds && state.positionSeconds >= state.durationSeconds * 0.95) {
      return null;
    }
    return state.positionSeconds;
  });
  let latestTimestampUrl = '';
  $effect(() => {
    const url = page.url;
    const time = startAtParam;
    const previousUrl = latestTimestampUrl;
    latestTimestampUrl = url.pathname;
    if (previousUrl === url.pathname && time !== null) {
      untrack(() => player?.seekTo(time, false));
    }
  });

  $effect(() => {
    if (!pendingNext) return;
    if (repeatEnabled || (!pendingNext.queued && !autoplayEnabled)) {
      cancelNext();
      return;
    }
    if (confirmNext) return;
    const deadline = Date.now() + 5000;
    countdown = 5;
    const timer = setInterval(() => {
      countdown = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
      if (countdown === 0) void playPendingNext();
    }, 150);
    return () => clearInterval(timer);
  });

  let archivedBranding = $state<Branding | null>(null);
  let showOriginal = $state(false);
  const usingAlternative = $derived(discovery.alternativeBranding && !showOriginal);
  const displayTitle = $derived(usingAlternative && archivedBranding?.title ? archivedBranding.title : detail?.title);
  const posterUrl = $derived(usingAlternative && archivedBranding?.thumbnail ? archivedBranding.thumbnail
    : detail?.thumbnailStoragePath ? `/api/media/watch/${mediaGuid}/thumbnail` : null);
  const credits = $derived((archivedBranding?.creators ?? []).filter((name) =>
    name.trim().toLowerCase() !== detail?.account.accountName.trim().toLowerCase()));

  $effect(() => {
    const id = mediaGuid;
    const thumbnail = discovery.alternativeBranding;
    let active = true;
    archivedBranding = null;
    showOriginal = false;
    if (id) void loadBranding(id, thumbnail).then((value) => { if (active) archivedBranding = value; });
    return () => { active = false; };
  });
  const captionTracks = $derived.by((): TextTrackSource[] => {
    const current = detail;
    if (!current) {
      return [];
    }
    return captionTracksAvailable.map((caption) => ({
      src: caption.url,
      srclang: caption.languageCode,
      label: captionSummary(caption),
      kind: caption.captionType === 'automatic_captions' ? 'captions' : 'subtitles',
      renderer: caption.renderer,
      sourceUrl: caption.sourceUrl
    }));
  });

  $effect(() => {
    if (mediaGuid) {
      void loadAll(mediaGuid);
    }
  });

  $effect(() => {
    const guid = mediaGuid;
    if (guid && page.url.searchParams.get('queue') === '1') untrack(() => dequeue(guid));
  });

  $effect(() => {
    const guid = mediaGuid;
    const url = streamUrl;
    if (!guid || loadError) {
      return;
    }
    audioRequest?.abort();
    audioMode = false;
    audioPreparing = false;
    audioError = '';
    modeResume = null;
    ++hlsPrepareSeq;
    hlsPreparing = false;
    preparingPreferredAudio = false;
    hlsResumePosition = null;
    hlsResumePlaying = false;
    nativeAudioSelection = null;
    triedPreferredAudio = '';
    hlsPlaybackUrl = null;
    void checkStreamAvailability(guid, url);
    return () => audioRequest?.abort();
  });

  async function loadAll(guid: string) {
    cancelNext();
    skippedNext.clear();
    livePosition = 0;
    queueOpen = false;
    upNext = [];
    detail = null;
    captionTracksAvailable = [];
    loadError = null;
    comments = [];
    commentTotal = 0;
    commentsHaveMore = false;
    commentPage = 1;
    descriptionExpanded = false;
    metaTab = 'details';
    technical = null;
    technicalError = null;
    watchState = null;
    watchStateLoaded = false;
    likeState = null;
    likeStateLoaded = false;
    likeBusy = false;
    suppressAutoComplete = false;
    lastProgressSentAt = 0;
    lastSentPosition = -1;
    selectedVersion = '';
    versions = [];
    selectedStorage = '';
    versionsLoading = false;
    streamChecking = false;
    streamError = null;
    ++hlsPrepareSeq;
    hlsPreparing = false;
    hlsPlaybackUrl = null;
    player = null;

    await Promise.all([
      loadDetail(guid),
      loadTechnical(guid),
      loadCaptionTracks(guid),
      loadComments(guid),
      loadUpNext(guid),
      untrack(() => loadWatchState(guid)),
      loadLikeState(guid),
      loadVersions(guid)
    ]);
  }

  function setAudioMode(enabled: boolean) {
    const snapshot = player?.playbackSnapshot();
    if (snapshot && (snapshot.position !== null || !modeResume)) modeResume = snapshot;
    audioMode = enabled;
  }

  function audioPlaybackFailed() {
    setAudioMode(false);
    audioError = 'The audio rendition could not play. Switched back to video.';
  }

  async function toggleAudioMode() {
    audioError = '';
    if (audioMode) {
      setAudioMode(false);
      return;
    }
    if (audioPreparing) {
      audioRequest?.abort();
      audioPreparing = false;
      return;
    }

    const url = audioUrl;
    const controller = new AbortController();
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(120_000)]);
    audioRequest = controller;
    audioPreparing = true;
    try {
      for (let first = true; ; first = false) {
        const response = await fetch(first ? url : `${url}&prepare=false`, {
          headers: { Range: 'bytes=0-0' }, cache: 'no-store', signal
        });
        if (response.status === 202) {
          const result = await response.json() as { status?: string };
          if (result.status === 'failed') throw new Error('Could not encode this audio rendition.');
        } else {
          void response.body?.cancel().catch(() => {});
          if (!response.ok) throw new Error(`Audio playback is unavailable (status ${response.status}).`);
          if (!signal.aborted && url === audioUrl) setAudioMode(true);
          return;
        }
        await new Promise((resolve) => setTimeout(resolve, 1500));
      }
    } catch (error) {
      if (!controller.signal.aborted && audioRequest === controller) {
        audioError = signal.aborted ? 'Audio is still preparing. Try again shortly.'
          : error instanceof Error ? error.message : 'Could not prepare audio.';
      }
    } finally {
      if (audioRequest === controller) audioPreparing = false;
    }
  }

  async function checkStreamAvailability(guid: string, url: string) {
    const seq = ++streamCheckSeq;
    streamChecking = true;
    streamError = null;
    try {
      const response = await fetch(url, { method: 'HEAD', cache: 'no-store' });
      if (seq !== streamCheckSeq || guid !== mediaGuid || url !== streamUrl) {
        return;
      }
      if (response.ok) {
        return;
      }
      if (response.status === 404) {
        streamError =
          'The archived media file is missing from storage. If this item was downloaded before the storage mount was fixed, queue it again with Force download enabled.';
        return;
      }
      if (requiresLogin(response.status)) {
        streamError = 'Your session has expired. Log in again before playback.';
        return;
      }
      if (response.status === 403) {
        streamError = 'You do not have permission to play this media.';
        return;
      }
      streamError = `The media stream is not available right now (status ${response.status}).`;
    } catch (err) {
      if (seq === streamCheckSeq && guid === mediaGuid && url === streamUrl) {
        streamError = err instanceof Error ? err.message : 'Could not check media stream availability.';
      }
    } finally {
      if (seq === streamCheckSeq && guid === mediaGuid && url === streamUrl) {
        streamChecking = false;
      }
    }
  }

  $effect(() => {
    const language = playbackPreferences.audioLanguage;
    const tracks = technical?.streams?.filter(stream => stream.streamType === 'audio') ?? [];
    if (audioMode || nativeAudioSelection !== false || streamChecking || streamError || selectedVersion || hlsPlaybackUrl
        || !language || tracks.length < 2) return;
    const preferred = preferredTrack(tracks, language, track => track.language);
    const attempt = `${streamUrl}:${language}`;
    if (!preferred || preferred === tracks[0] || triedPreferredAudio === attempt) return;
    triedPreferredAudio = attempt;
    untrack(() => void prepareCompatibleStream(true));
  });

  async function prepareCompatibleStream(preferredAudio = false) {
    if (hlsPlaybackUrl) {
      streamError = 'The compatible stream could not be played in this browser.';
      return;
    }
    if (hlsPreparing) {
      if (!preferredAudio) preparingPreferredAudio = false;
      return;
    }
    const url = hlsManifestUrl;
    const seq = ++hlsPrepareSeq;
    hlsPreparing = true;
    preparingPreferredAudio = preferredAudio;
    streamError = null;
    try {
      while (seq === hlsPrepareSeq && url === hlsManifestUrl) {
        const response = await fetch(url, { cache: 'no-store' });
        if (seq !== hlsPrepareSeq || url !== hlsManifestUrl) return;
        if (response.status === 200) {
          if (preparingPreferredAudio) {
            const manifest = await response.text();
            if (seq !== hlsPrepareSeq || url !== hlsManifestUrl || !manifest.includes('#EXT-X-MEDIA:TYPE=AUDIO')) return;
          }
          if (audioMode) return;
          modeResume = player?.playbackSnapshot() ?? modeResume;
          hlsResumePosition = livePosition > 0 ? livePosition : null;
          hlsResumePlaying = player?.isPlaying() ?? false;
          hlsPlaybackUrl = url;
          return;
        }
        if (response.status !== 202) {
          throw new Error(`Compatible stream could not be prepared (status ${response.status}).`);
        }
        const result = await response.json() as { status?: string };
        if (result.status === 'failed') {
          throw new Error('The compatible stream could not be encoded. Check the rendition queue for details.');
        }
        await new Promise((resolve) => setTimeout(resolve, 2000));
      }
    } catch (error) {
      if (seq === hlsPrepareSeq && !preparingPreferredAudio) {
        streamError = error instanceof Error ? error.message : 'Compatible stream is unavailable.';
      }
    } finally {
      if (seq === hlsPrepareSeq) {
        hlsPreparing = false;
        preparingPreferredAudio = false;
      }
    }
  }

  async function loadVersions(guid: string) {
    versionsLoading = true;
    try {
      const response = await getMetadataVersions(guid);
      if (guid !== mediaGuid) return;
      versions = response.versions ?? [];
      // Default to the storage that holds the latest version, matching the previous
      // "resolve latest" playback behaviour.
      const latest = versions.reduce<MetadataVersion | null>((best, version) => best === null || version.versionNum > best.versionNum ? version : best, null);

      selectedStorage = latest?.storageKey ?? '';
    } catch {
      if (guid === mediaGuid) {
        versions = [];
        selectedStorage = '';
      }
    } finally {
      if (guid === mediaGuid) versionsLoading = false;
    }
  }

  function selectStorage(key: string) {
    if (key !== selectedStorage) {
      selectedStorage = key;
      // Versions are storage-specific; fall back to the newest one in the chosen storage.
      selectedVersion = '';
    }
    storageMenuOpen = false;
  }

  async function loadWatchState(guid: string) {
    if (viewing.privateMode) {
      watchStateLoaded = true;
      return;
    }
    try {
      const state = await getWatchState(guid);
      if (guid === mediaGuid && !viewing.privateMode) watchState = state;
    } catch {
      // Playback works without saved progress.
    } finally {
      if (guid === mediaGuid) watchStateLoaded = true;
    }
  }

  async function loadLikeState(guid: string) {
    try {
      likeState = await getLikeState(guid);
    } catch {
      likeState = null;
    } finally {
      likeStateLoaded = true;
    }
  }

  function handlePlaybackProgress(positionSeconds: number, durationSeconds: number | null) {
    livePosition = positionSeconds;
    if (viewing.privateMode) return;
    const now = Date.now();
    if (now - lastProgressSentAt < 10_000 || Math.abs(positionSeconds - lastSentPosition) < 2) {
      return;
    }
    lastProgressSentAt = now;
    lastSentPosition = positionSeconds;

    const nearEnd = durationSeconds !== null && positionSeconds >= durationSeconds * 0.95;
    const completed = watched || nearEnd && !suppressAutoComplete;
    const guid = mediaGuid;
    updateWatchState(guid, { positionSeconds, durationSeconds, completed })
      .then((state) => {
        if (guid === mediaGuid) {
          watchState = state;
        }
      })
      .catch(() => {
        // Progress reporting is best-effort; the next tick retries.
      });
  }

  function handlePlaybackEnded() {
    suppressAutoComplete = false;
    const guid = mediaGuid;
    if (!viewing.privateMode) {
      const duration = watchState?.durationSeconds ?? detail?.durationSeconds ?? null;
      void updateWatchState(guid, { positionSeconds: duration, durationSeconds: duration, completed: true })
        .then((state) => {
          if (guid === mediaGuid && !viewing.privateMode) watchState = state;
        })
        .catch(() => {});
    }
    skippedNext.clear();
    void offerNext(guid);
  }

  function cancelNext() {
    ++nextRequest;
    pendingNext = null;
  }

  async function playPendingNext() {
    const target = pendingNext;
    if (!target) return;
    cancelNext();
    if (target.queued && !viewing.queue.some((entry) => guidKey(entry.mediaGuid) === guidKey(target.guid))) {
      await offerNext(mediaGuid);
      return;
    }
    await goto(target.url);
  }

  function skipPendingNext() {
    const target = pendingNext;
    if (!target) return;
    cancelNext();
    skippedNext.add(guidKey(target.guid));
    if (target.queued) dequeue(target.guid);
    void offerNext(mediaGuid);
  }

  async function offerNext(current: string) {
    const request = ++nextRequest;
    if (repeatEnabled) return;

    const eligible = (guid: string) => guidKey(guid) !== guidKey(current) && !skippedNext.has(guidKey(guid));
    const queue = playbackPreferences.direction === 'reverse' ? viewing.queue.toReversed() : viewing.queue;
    const queued = queue.find((entry) => eligible(entry.mediaGuid));
    let target = queued ? `/watch/${queued.mediaGuid}?queue=1` : null;
    if (!target && autoplayEnabled) target = await pickNextTarget(current, eligible);
    if (!target || current !== mediaGuid || request !== nextRequest) return;

    const guid = target.split(/[/?]/)[2];
    let title = queued?.title ?? upNext.find((card) => guidKey(card.mediaGuid) === guidKey(guid))?.title;
    if (!title) {
      try {
        const response = await fetch(`/api/metadata/${guid}`, { signal: AbortSignal.timeout(3000) });
        if (response.ok) title = ((await response.json()) as { title?: string }).title;
      } catch {
        // The next item remains playable without its preview metadata.
      }
    }
    if (current !== mediaGuid || request !== nextRequest) return;
    countdown = 5;
    pendingNext = { url: target, guid, title: title ?? 'Next video', queued: Boolean(queued) };
  }

  async function pickNextTarget(current: string, eligible: (guid: string) => boolean): Promise<string | null> {
    const reverse = playbackPreferences.direction === 'reverse';
    if (shortsMode) {
      const index = shortsList.findIndex(id => guidKey(id) === guidKey(current));
      if (index < 0) return null;
      const candidates = reverse ? shortsList.slice(0, index).reverse() : shortsList.slice(index + 1);
      const next = candidates.find(eligible);
      return next ? shortsWatchUrl(next) : null;
    }

    if (userListId || platformListId) {
      if (playlistEntriesFor !== (userListId ?? platformListId)) return null;
      const listQuery = userListId
        ? `?ulist=${encodeURIComponent(userListId)}`
        : `?list=${encodeURIComponent(platformListId ?? '')}`;
      const index = playlistGuids.findIndex((guid) => guid !== null && guidKey(guid) === guidKey(current));
      const ordered = index < 0 ? (reverse ? playlistGuids.toReversed() : playlistGuids)
        : reverse ? playlistGuids.slice(0, index).reverse() : playlistGuids.slice(index + 1);
      const pool = (shuffleEnabled ? playlistGuids : ordered)
        .filter((guid): guid is string => guid !== null && eligible(guid));
      if (!pool.length) return null;
      const next = shuffleEnabled ? pool[Math.floor(Math.random() * pool.length)] : pool[0];
      return `/watch/${next}${listQuery}`;
    }

    if (shuffleEnabled) {
      try {
        const response = await fetch(`/api/metadata/random?exclude=${encodeURIComponent(current)}`);
        if (response.ok) {
          const data = await response.json() as { mediaGuid?: string };
          if (data.mediaGuid && eligible(data.mediaGuid)) {
            const metadata = await fetch(`/api/metadata/${data.mediaGuid}`);
            if (metadata.ok) {
              const item = await metadata.json() as UpNextCard;
              if (!browsingHidden(item)) return `/watch/${data.mediaGuid}`;
            }
          }
        }
      } catch {
        // Fall back to the archived suggestions.
      }
    }
    const next = (reverse ? visibleUpNext.toReversed() : visibleUpNext).find((card) => eligible(card.mediaGuid));
    return next ? `/watch/${next.mediaGuid}` : null;
  }

  async function toggleWatched() {
    if (viewing.privateMode || watchedBusy || !watchStateLoaded) {
      return;
    }
    watchedBusy = true;
    const guid = mediaGuid;
    try {
      const state = watched ? await markUnwatched(guid) : await markWatched(guid);
      suppressAutoComplete = !state.completed;
      if (guid === mediaGuid) {
        watchState = state;
      }
    } catch {
      // Leave the current toggle state; the user can retry.
    } finally {
      watchedBusy = false;
    }
  }

  async function toggleLike() {
    if (likeBusy || !likeStateLoaded) {
      return;
    }
    likeBusy = true;
    const guid = mediaGuid;
    try {
      const state = liked ? await unlikeMedia(guid) : await likeMedia(guid);
      if (guid === mediaGuid) {
        likeState = state;
      }
    } catch {
      // Leave the current toggle state; the user can retry.
    } finally {
      likeBusy = false;
    }
  }

  async function loadDetail(guid: string) {
    try {
      const response = await fetch(`/api/metadata/${guid}`);
      if (guid !== mediaGuid) return;
      if (!response.ok) {
        loadError =
          requiresLogin(response.status)
            ? 'Your session has expired — log in again from the button in the top bar.'
            : response.status === 404
              ? 'This video does not exist on the server.'
              : `Could not load the video (status ${response.status}).`;
        return;
      }
      const result = await response.json() as Detail;
      if (guid === mediaGuid) detail = result;
    } catch(err) {
      if (guid === mediaGuid) loadError = err instanceof Error ? err.message : 'Could not load the video.';
    }
  }

  async function loadCaptionTracks(guid: string) {
    try {
      const tracks = await listCaptionTracks(guid);
      if (guid === mediaGuid) {
        captionTracksAvailable = tracks;
      }
    } catch {
      // Captions are optional; playback and metadata can still load without them.
    }
  }

  async function loadComments(guid: string) {
    try {
      const allComments: Comment[] = [];
      let page = 1;
      let totalCount = 0;

      while (true) {
        const response = await fetch(`/api/metadata/${guid}/comments?page=${page}&pageSize=${commentsPageSize}`);
        if (!response.ok) {
          return;
        }

        const data = await response.json() as { 
          items: Comment[];
          page: number;
          totalCount: number;
          hasMore: boolean;
        };

        allComments.push(...data.items);
        totalCount = data.totalCount;
        commentPage = data.page;

        if (!data.hasMore) {
          break;
        }

        page += 1;
      }

      comments = allComments;
      commentTotal = totalCount;
      commentsHaveMore = false;
    } catch {
      // Comments are secondary; the player is the page's real content.
    }
  }

  function buildCommentThreads(items: Comment[]): CommentNode[] {
    const nodes = new Map<string, CommentNode>();
    const roots: CommentNode[] = [];

    for (const comment of items) {
      nodes.set(comment.commentId, { ...comment, replies: [] });
    }

    for (const node of nodes.values()) {
      const parentId = node.parentCommentId?.trim();
      const parent = parentId ? nodes.get(parentId) : null;
      if (parent) {
        parent.replies.push(node);
      } else {
        roots.push(node);
      }
    }

    const compare = (left: CommentNode, right: CommentNode) => (right.isPinned ? 1 : 0) - (left.isPinned ? 1 : 0) || new Date(right.commentTimestamp).getTime() - new Date(left.commentTimestamp).getTime() || left.commentId.localeCompare(right.commentId);
    const compareReplies = (left: CommentNode, right: CommentNode) => new Date(left.commentTimestamp).getTime() - new Date(right.commentTimestamp).getTime() || left.commentId.localeCompare(right.commentId);

    const sortTree = (nodesToSort: CommentNode[], isReplyLevel: boolean) => {
      nodesToSort.sort(isReplyLevel ? compareReplies : compare);
      for (const node of nodesToSort) {
        if (node.replies.length > 0) {
          sortTree(node.replies, true);
        }
      }
    };

    sortTree(roots, false);
    return roots;
  }

  async function loadUpNext(guid: string) {
    try {
      const response = await fetch('/api/metadata?page=1&pageSize=12&sortBy=release_date&sortOrder=desc');
      if (!response.ok) {
        return;
      }
      const data = await response.json() as { items: UpNextCard[] };
      if (guid === mediaGuid) upNext = data.items.filter((item) => guidKey(item.mediaGuid) !== guidKey(guid));
    } catch {
      // The rail is optional.
    }
  }

  function openTechnicalTab() {
    metaTab = 'technical';
  }

  async function loadTechnical(guid: string) {
    try {
      const response = await fetch(`/api/metadata/${guid}/technical`);
      if (guid !== mediaGuid) return;
      if (!response.ok) {
        technicalError =
          response.status === 404
            ? 'No technical metadata was archived for this video.'
            : `Could not load technical metadata (status ${response.status}).`;
        return;
      }
      const result = await response.json() as Technical;
      if (guid === mediaGuid) technical = result;
    } catch(err) {
      if (guid === mediaGuid) technicalError = err instanceof Error ? err.message : 'Could not load technical metadata.';
    }
  }

  function formatFullDate(iso: string | null | undefined): string | null {
    if (!iso) {
      return null;
    }
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) {
      return null;
    }
    return date.toLocaleDateString(undefined, { year: 'numeric', month: 'long', day: 'numeric' });
  }

  function formatTicks(ticks: number | null | undefined): string | null {
    return ticks && ticks > 0 ? formatDuration(ticks / 10_000_000) : null;
  }

  function ticksToSeconds(ticks: number | null | undefined): number {
    return ticks && ticks > 0 ? ticks / 10_000_000 : 0;
  }

  function seekToChapter(startTicks: number) {
    player?.seekTo(ticksToSeconds(startTicks), true);
  }

  function formatBitRate(bps: number | null | undefined): string | null {
    if (!bps || bps <= 0) {
      return null;
    }
    return bps >= 1_000_000 ? `${(bps / 1_000_000).toFixed(1)} Mbps` : `${Math.round(bps / 1000)} kbps`;
  }

  function seriesSummary(series: Series): string {
    const season = series.seasonName
      ? `${series.seasonName} (Season ${series.seasonNumber})`
      : `Season ${series.seasonNumber}`;
    return `${series.seriesName} · ${season} · Episode ${series.episodeNumber}: ${series.episodeName}`;
  }

  function musicSummary(music: Music): string {
    return [
      `${music.trackTitle} (track ${music.trackNumber})`,
      music.albumTitle,
      music.composer ? `composed by ${music.composer}` : null,
      music.releaseYear ? String(music.releaseYear) : null
    ]
      .filter(Boolean)
      .join(' · ');
  }

  function captionSummary(caption: CaptionTrack): string {
    const label = caption.name || caption.languageCode;
    return caption.captionType === 'automatic_captions' ? `${label} (auto)` : label;
  }

  function streamSummary(stream: TechnicalStream): string {
    const parts: (string | null)[] = [];
    if (stream.video) {
      parts.push(`${stream.video.width}×${stream.video.height}`);
      if (stream.video.avgFrameRate > 0) {
        parts.push(`${Math.round(stream.video.avgFrameRate * 100) / 100} fps`);
      }
      if (stream.video.hdrType && stream.video.hdrType.toLowerCase() !== 'none') {
        parts.push(stream.video.hdrType);
      }
      if (stream.video.profile) {
        parts.push(stream.video.profile);
      }
    }
    if (stream.audio) {
      parts.push(stream.audio.channelLayout || `${stream.audio.channels}ch`);
      if (stream.audio.sampleRateHz > 0) {
        parts.push(`${(stream.audio.sampleRateHz / 1000).toFixed(1)} kHz`);
      }
      if (stream.audio.profile) {
        parts.push(stream.audio.profile);
      }
    }
    parts.push(formatBitRate(stream.bitRate));
    if (stream.bitDepth) {
      parts.push(`${stream.bitDepth}-bit`);
    }
    if (stream.language) {
      parts.push(stream.language);
    }
    return parts.filter(Boolean).join(' · ');
  }

  const detailRows = $derived.by(() => {
    if (!detail) {
      return [] as { label: string; value: string; href?: string }[];
    }
    const rows: { label: string; value: string; href?: string }[] = [];
    const push = (label: string, value: string | null | undefined, href?: string) => {
      if (value) {
        rows.push(href ? { label, value, href } : { label, value });
      }
    };
    push('Released', formatFullDate(detail.releaseDate));
    push('Duration', formatDuration(detail.durationSeconds));
    push('Views', detail.viewCount?.toLocaleString());
    push('Likes', detail.likeCount?.toLocaleString());
    push('Dislikes', detail.dislikeCount?.toLocaleString());
    push('Rating', detail.averageRating != null ? detail.averageRating.toFixed(1) : null);
    push('Comments', detail.commentCount?.toLocaleString());
    push('Age limit', detail.ageLimit ? `${detail.ageLimit}+` : null);
    push('Availability', detail.availability);
    push('Live broadcast', detail.wasLive ? 'Yes' : null);
    push('Location', detail.location);
    push('Source', detail.webpageUrl, detail.webpageUrl ?? undefined);
    push('External ID', detail.externalMediaId);
    push(
      'Captions',
      captionTracksAvailable.length > 0 ? captionTracksAvailable.map(captionSummary).join(', ') : null
    );
    push('Metadata archived', formatFullDate(detail.metadataScrapedAt));
    return rows;
  });

  function upNextMeta(card: UpNextCard): string {
    return [formatCount(card.viewCount), formatRelativeDate(card.releaseDate)]
      .filter(Boolean)
      .join(' · ');
  }

  function thumbnailUrl(card: UpNextCard): string | null {
    return card.thumbnailStoragePath ? `/api/media/watch/${card.mediaGuid}/thumbnail` : null;
  }

  function hideBrokenImage(event: Event) {
    if (event.currentTarget instanceof HTMLImageElement) {
      event.currentTarget.hidden = true;
    }
  }
</script>

{#snippet upNextOverlay()}
  {#if pendingNext}
    <div class="absolute inset-0 z-20 grid place-items-center overflow-auto bg-black/85 p-2 text-white sm:p-5">
      <div class="flex max-w-xl flex-wrap items-center justify-center gap-3" aria-label="Up next">
        <img class="hidden aspect-video w-36 rounded object-cover sm:block"
          src={`/api/media/watch/${pendingNext.guid}/thumbnail`} alt="" onerror={hideBrokenImage} />
        <div class="min-w-0 space-y-2">
          <p class="text-xs text-white/70">{confirmNext ? 'Up next' : `Up next in ${countdown}s`}</p>
          <p class="line-clamp-2 font-semibold">{pendingNext.title}</p>
          <div class="flex flex-wrap gap-1">
            <button type="button" class="btn btn-xs btn-primary sm:btn-sm" onclick={playPendingNext}>Play now</button>
            <button type="button" class="btn btn-xs btn-neutral sm:btn-sm" onclick={skipPendingNext}>Skip</button>
            <button type="button" class="btn btn-xs btn-neutral sm:btn-sm" onclick={cancelNext}>Cancel</button>
          </div>
        </div>
      </div>
    </div>
  {/if}
{/snippet}

<svelte:head>
  <title>{displayTitle ? `${displayTitle} · FrostStream` : 'Watch · FrostStream'}</title>
</svelte:head>

<div
  class={focusMode
    ? 'fixed inset-0 z-50 grid min-h-0 grid-cols-1 grid-rows-[minmax(0,1fr)] gap-4 overflow-hidden bg-base-100 p-3 lg:grid-cols-[minmax(0,1fr)_minmax(24rem,32rem)] lg:p-5'
    : shortsMode ? 'mx-auto grid max-w-6xl gap-6 lg:grid-cols-[minmax(0,1fr)_350px]'
      : 'grid gap-8 xl:grid-cols-[minmax(0,1fr)_360px]'}
  bind:this={focusContainer}
>
  <section class={focusMode ? 'min-h-0 min-w-0' : 'min-w-0'} aria-label="Video player" bind:this={videoColumnEl}>
    {#if loadError}
      <div
        class="alert alert-error flex aspect-video items-center justify-center p-6 text-sm"
        role="alert"
      >
        <CircleAlert class="h-5 w-5 shrink-0" />
        <span>{loadError}</span>
      </div>
    {:else}
      {#if shortsMode && !focusMode}
        <div class="mx-auto mb-3 flex max-w-lg flex-wrap items-center justify-between gap-2">
          <a class="btn btn-sm btn-ghost" href="/library/shorts">Back to Shorts</a>
          <div class="flex gap-2" aria-label="Shorts navigation">
            <button type="button" class="btn btn-sm" disabled={!adjacentShort(-1)} onclick={() => navigateShort(-1)}
              aria-label="Previous Short" title="Previous Short (↑)"><ChevronUp class="size-4" /></button>
            <button type="button" class="btn btn-sm" disabled={!adjacentShort(1)} onclick={() => navigateShort(1)}
              aria-label="Next Short" title="Next Short (↓)"><ChevronDown class="size-4" /></button>
          </div>
          {#if shortsError}<p role="status" class="w-full text-sm">{shortsError}</p>{/if}
        </div>
      {/if}
      {#if detail && !focusMode}
        <div class="mb-2 flex flex-wrap items-center justify-end gap-2">
          {#if canSwitchMode}
            <button type="button" class="btn btn-sm" onclick={toggleAudioMode}
              disabled={streamChecking || !watchStateLoaded || !!streamError || (hlsPreparing && !preparingPreferredAudio)}>
              {#if audioMode}<Video class="size-4" />Switch to video
              {:else if audioPreparing}<span class="loading loading-spinner loading-xs"></span>Cancel audio preparation
              {:else}<Music2 class="size-4" />Switch to audio{/if}
            </button>
          {/if}
          {#if audioPreparing}<span role="status" class="text-sm">Preparing audio…</span>{/if}
          <button type="button" class="btn btn-sm" bind:this={queueTrigger} onclick={toggleQueue}
            aria-expanded={queueOpen} aria-controls="watch-session-queue">
            <ListMusic class="size-4" />Queue{#if upcomingCount}<span class="badge badge-sm">{upcomingCount}</span>{/if}
          </button>
        </div>
        {#if audioError}<p role="alert" class="mb-2 text-sm text-error">{audioError}</p>{/if}
      {/if}

      <div class={['relative overflow-hidden rounded-box bg-black shadow-2xl shadow-black/30',
        focusMode ? 'h-full min-h-0' : shortsMode ? 'mx-auto aspect-[9/16] w-[min(100%,42.75dvh)] max-w-lg' : 'aspect-video']}>
        {#if !watchStateLoaded || streamChecking || (hlsPreparing && !preparingPreferredAudio)}
          <div class="grid h-full w-full place-items-center">
            <div class="text-center text-sm text-white/70">
              <span class="loading loading-spinner loading-md"></span>
              {#if hlsPreparing}<p class="mt-3">Preparing a compatible stream…</p>{/if}
            </div>
          </div>
        {:else if streamError}
          <div class="flex h-full items-center justify-center p-6">
            <div class="max-w-xl rounded-box border-[length:var(--border)] border-warning/30 bg-warning/10 p-5 text-center text-warning">
              <CircleAlert class="mx-auto h-8 w-8 text-warning" />
              <h2 class="mt-3 text-base font-bold text-warning">Playback unavailable</h2>
              <p class="mt-2 text-sm leading-6 text-warning">{streamError}</p>
            </div>
          </div>
        {:else}
          {#key playerUrl}
            <VideoJs10Player
              bind:this={player}
              src={playerUrl}
              hls={!audioMode && hlsPlaybackUrl !== null}
              audioOnly={audioMode}
              restorePlayback={modeResume}
              poster={posterUrl}
              tracks={audioMode ? [] : captionTracks}
              startTime={hlsPlaybackUrl ? hlsResumePosition ?? resumeTime : resumeTime}
              loop={repeatEnabled}
              autoplay={playerAutoplay}
              repeatEnabled={repeatEnabled}
              shuffleEnabled={shuffleEnabled}
              focusAvailable={chatAvailable}
              focusActive={focusMode}
              onToggleRepeat={toggleRepeat}
              onToggleShuffle={toggleShuffle}
              onToggleFocus={toggleFocusMode}
              onFocusToFullscreen={exitFocusModeForPlayerFullscreen}
              activityMediaGuid={mediaGuid}
              privateViewing={viewing.privateMode}
              onProgress={handlePlaybackProgress}
              onEnded={handlePlaybackEnded}
              onPlaybackStalled={audioMode ? audioPlaybackFailed : () => prepareCompatibleStream()}
              onAudioCapability={(supported) => { if (!audioMode && !hlsPlaybackUrl) nativeAudioSelection = supported; }}
              {timeline}
              onVerticalNavigate={shortsMode ? navigateShort : undefined}
              overlay={upNextOverlay}
            />
          {/key}
        {/if}
      </div>
    {/if}

    {#if !focusMode}
    {#if detail}
      {#if sponsorLegend.length && !streamError}
        <div class="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-base-content/75" aria-label="SponsorBlock legend">
          {#each sponsorLegend as category (category)}
            <span class="inline-flex items-center gap-1.5">
              <span class="size-2.5 rounded-sm border border-base-content/30" style:background-color={sponsorColor(category)}></span>
              {sponsorCategories[category]}
            </span>
          {/each}
          <a class="link-hover" href="/profile/playback#sponsorblock">Marker settings</a>
        </div>
      {/if}
      <h1 class="mt-4 text-xl font-bold tracking-tight text-base-content sm:text-2xl">{displayTitle}</h1>
      <a class="btn btn-sm btn-ghost mt-2" href={'/household?media='+mediaGuid}>{t('Share, recommend or watch together')}</a>
      {#if discovery.alternativeBranding && (archivedBranding?.title || archivedBranding?.thumbnail)}
        <button type="button" class="btn btn-ghost btn-xs mt-1" onclick={() => showOriginal = !showOriginal}>
          {showOriginal ? 'Show DeArrow branding' : 'Show original branding'}
        </button>
      {/if}

      <div class="mt-3 flex flex-wrap items-center justify-between gap-3">
          <div class="flex items-center gap-3">
            <a
              href={`/channel/${detail.account.accountId}`}
              aria-label={`Open ${detail.account.accountName}'s channel`}
              class={`relative grid h-10 w-10 shrink-0 place-items-center overflow-hidden rounded-full bg-gradient-to-br ${accentFor(detail.account.accountName)} text-xs font-bold text-base-content`}
            >
              {initialsFor(detail.account.accountName)} 
              <img
                src={`/api/media/watch/accounts/${detail.account.accountId}/avatar`}
                alt=""
                loading="lazy"
                decoding="async"
                class="absolute inset-0 h-full w-full object-cover"
                onerror={hideBrokenImage}
              />
            </a>
            <div class="min-w-0">
            <p class="flex items-center gap-1 text-sm font-semibold text-base-content/90">
              <a href={`/channel/${detail.account.accountId}`} class="hover:text-base-content">
                {detail.account.accountName}
              </a>
                {#if detail.account.isVerified}
                  <span class="text-primary" title="Verified">✓</span>
                {/if}
              </p>
              {#if formatCount(detail.account.followerCount)}
                <p class="text-xs text-base-content/50">{formatCount(detail.account.followerCount)} subscribers</p>
              {:else}
                <p class="text-xs text-base-content/50">@{detail.account.accountHandle}</p>
              {/if}
            </div>
          </div>

        <div class="flex items-center gap-2" bind:this={controlsRowEl}>
            <button
              type="button"
              onclick={toggleLike}
              disabled={!likeStateLoaded || likeBusy}
              aria-pressed={liked}
              aria-label={liked ? 'Remove from favorites' : 'Add to favorites'}
              title={liked ? 'Remove from favorites' : 'Add to favorites'}
              class="btn btn-sm btn-neutral px-2 text-xs disabled:opacity-60"
            >
            <Heart class="h-4 w-4" fill={liked ? 'currentColor' : 'none'} />
            </button>
            <button
              type="button"
              onclick={toggleWatched}
              disabled={viewing.privateMode || !watchStateLoaded || watchedBusy}
              aria-pressed={watched}
              title={watched ? 'Mark as unwatched' : 'Mark as watched'}
              class="btn btn-sm btn-neutral text-xs disabled:opacity-60"
            >
              <CircleCheck class="h-4 w-4" />
              {#if watched}
                {t('Watched')}
              {:else}
                Mark watched
              {/if}
            </button>
            <CastDropdown
              mediaGuid={mediaGuid}
              title={displayTitle ?? detail.title}
              posterUrl={posterUrl}
              captionLanguages={captionTracksAvailable}
              position={livePosition}
              storageKey={selectedStorage || null}
              version={selectedVersion ? Number(selectedVersion) : null}
            />
            {#if storageOptions.length > 0}
              <div class="relative" bind:this={storageMenuContainer}>
                <button
                  type="button"
                  onclick={() => storageMenuOpen = !storageMenuOpen}
                  aria-haspopup="menu"
                  aria-expanded={storageMenuOpen}
                  disabled={versionsLoading}
                  class="btn btn-sm btn-neutral text-xs disabled:cursor-wait disabled:opacity-60"
                >
                  {#if versionsLoading}
                    <span class="loading loading-spinner loading-xs"></span>
                    Storage
                  {:else}
                    Storage 
                  <span class="badge badge-ghost badge-sm max-w-24 truncate">{selectedStorageLabel}</span>
                    <ChevronDown class="h-3.5 w-3.5" />
                  {/if}
                </button>

                {#if storageMenuOpen}
                  <div
                    class="absolute right-0 z-30 mt-2 w-64 rounded-box border-[length:var(--border)] border-base-300 bg-base-200/95 p-2 shadow-2xl shadow-black/50 backdrop-blur"
                    role="menu"
                    aria-label="Select storage backend"
                  >
                    <div class="space-y-1">
                      {#each storageOptions as option (option.value)}
                        <button
                          type="button"
                          role="menuitemradio"
                          aria-checked={selectedStorage === option.value}
                          onclick={() => selectStorage(option.value)}
                          class={[
                            'flex w-full items-center justify-between gap-3 rounded-field px-3 py-2 text-left text-sm transition',
                            selectedStorage === option.value
                              ? 'bg-primary/15 text-primary'
                              : 'text-base-content/90 hover:bg-base-300/70'
                          ]}
                        >
                          <span class="truncate">{option.name}</span>
                          {#if selectedStorage === option.value}
                            <CircleCheck class="h-4 w-4 shrink-0 text-primary" />
                          {/if}
                        </button>
                      {/each}
                    </div>
                  </div>
                {/if}
              </div>
            {/if}
            <div class="relative" bind:this={versionMenuContainer}>
              <button
                type="button"
                onclick={() => versionMenuOpen = !versionMenuOpen}
                aria-haspopup="menu"
                aria-expanded={versionMenuOpen}
                disabled={versionsLoading}
                class="btn btn-sm btn-neutral text-xs disabled:cursor-wait disabled:opacity-60"
              >
                {#if versionsLoading}
                  <span class="loading loading-spinner loading-xs"></span>
                  Versions
                {:else}
                  Version 
                <span class="badge badge-ghost badge-sm max-w-24 truncate">{selectedVersionLabel}</span>
                  <ChevronDown class="h-3.5 w-3.5" />
                {/if}
              </button>

              {#if versionMenuOpen}
                <div
                  class="absolute right-0 z-30 mt-2 w-64 rounded-box border-[length:var(--border)] border-base-300 bg-base-200/95 p-2 shadow-2xl shadow-black/50 backdrop-blur"
                  role="menu"
                  aria-label="Select media version"
                >
                  <div class="space-y-1">
                    {#each mediaVersionOptions as option (option.value)}
                      <button
                        type="button"
                        role="menuitemradio"
                        aria-checked={selectedVersion === option.value}
                        onclick={() => {
                          selectedVersion = option.value;
                          versionMenuOpen = false;
                        }}
                        class={[
                          'flex w-full items-center justify-between gap-3 rounded-field px-3 py-2 text-left text-sm transition',
                          selectedVersion === option.value
                            ? 'bg-primary/15 text-primary'
                            : 'text-base-content/90 hover:bg-base-300/70'
                        ]}
                      >
                        <span class="truncate">{option.name}</span>
                        {#if selectedVersion === option.value}
                          <CircleCheck class="h-4 w-4 shrink-0 text-primary" />
                        {/if}
                      </button>
                    {/each}
                  </div>
                </div>
              {/if}
            </div>
            {#key mediaGuid}
              <MediaActions {mediaGuid} title={detail.title} creator={detail.account.accountName}
                seconds={livePosition} duration={detail.durationSeconds} queue={false} />
              <OrganizeVideo media={detail} />
              <ShareTimestamp {mediaGuid} position={livePosition} duration={detail.durationSeconds} />
            {/key}
            <div class="relative" bind:this={moreMenuContainer}>
              <button
                type="button"
                aria-label="More actions"
                aria-haspopup="menu"
                aria-expanded={moreMenuOpen}
                onclick={() => moreMenuOpen = !moreMenuOpen}
                class="btn btn-sm btn-neutral px-2 text-xs"
            >
              <Ellipsis class="h-4 w-4" />
            </button>

              {#if moreMenuOpen}
                <div
                  class="absolute right-0 top-full z-40 mt-2 w-80 rounded-box border-[length:var(--border)] border-base-content/20 bg-base-100 p-1.5 shadow-2xl shadow-black/50"
                  role="menu"
                  aria-label="More actions"
                >
                  <a
                    role="menuitem"
                    href={`/search?similar=${mediaGuid}`}
                    onclick={() => moreMenuOpen = false}
                    class="flex items-center gap-2.5 rounded-field px-3 py-2 text-sm font-medium text-base-content/90 transition hover:bg-base-300/70"
                  >
                    <Search class="h-4 w-4 text-base-content/50" />
                    Find similar
                  </a>
                  <button
                    type="button"
                    role="menuitem"
                    onclick={() => noteMenuOpen = !noteMenuOpen}
                    class="flex w-full items-center justify-between gap-2.5 rounded-field px-3 py-2 text-left text-sm font-medium text-base-content/90 transition hover:bg-base-300/70"
                  >
                    <span class="flex items-center gap-2.5">
                    <Pencil class={['h-4 w-4', detail.userNote ? 'text-primary' : 'text-base-content/50']} />
                      Notes and bookmarks
                    </span>
                    {#if noteMenuOpen}
                      <ChevronUp class="h-3.5 w-3.5 text-base-content/50" />
                    {:else}
                      <ChevronDown class="h-3.5 w-3.5 text-base-content/50" />
                    {/if}
                  </button>
                  {#if noteMenuOpen}
                  <div class="mt-1 rounded-field border-[length:var(--border)] border-base-content/20 bg-base-200/45 p-3">
                      <TargetNotePanel
                        targetType="video"
                        targetId={mediaGuid}
                        targetLabel="Video"
                        initialNote={detail.userNote ?? null}
                        embedded
                        initialOpen
                        onChange={(note) => {
                          if (detail) {
                            detail = { ...detail, userNote: note };
                          }
                        }}
                      />
                      <div class="mt-3 border-t border-base-300 pt-3">
                        <SavedVideos type="bookmark" {mediaGuid} duration={detail.durationSeconds}
                          onSeek={(seconds) => { player?.seekTo(seconds); moreMenuOpen = false; }} />
                      </div>
                    </div>
                  {/if}
                </div>
              {/if}
            </div>
          </div>
        </div>

      <div class="mt-4 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
        <div class="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm font-semibold text-base-content/80">
          {#if formatViews(detail.viewCount)}<span>{formatViews(detail.viewCount)}</span>{/if}
          {#if formatRelativeDate(detail.releaseDate)}<span class="text-base-content/50">·</span><span>{formatRelativeDate(detail.releaseDate)}</span>{/if}
            {#if detail.likeCount != null}
            <span class="inline-flex items-center gap-1 text-base-content/60" title="Provider likes at download time">
                <ThumbsUp class="h-3.5 w-3.5" />
                {formatCount(detail.likeCount) ?? detail.likeCount.toLocaleString()}
              </span>
            {/if}
            {#if detail.dislikeCount != null}
            <span class="inline-flex items-center gap-1 text-base-content/50" title="Provider dislikes at download time">
                <ThumbsDown class="h-3.5 w-3.5" />
                {formatCount(detail.dislikeCount) ?? detail.dislikeCount.toLocaleString()}
              </span>
            {/if}
            {#each detail.tags.slice(0, 6) as tag}
            <span class="rounded-full bg-base-300/80 px-2.5 py-0.5 text-xs font-medium text-base-content/60">
              #{tag}
            </span>
            {/each}
          </div>
          {#if detail.description}
            <p
              class={[
                'mt-3 whitespace-pre-line text-sm leading-6 text-base-content/60',
                !descriptionExpanded && 'line-clamp-3'
              ]}
          >
            {detail.description}
          </p>
            <button
              type="button"
              onclick={() => descriptionExpanded = !descriptionExpanded}
              class="mt-2 flex items-center gap-1 text-xs font-semibold text-base-content/50 transition hover:text-base-content/80"
            >
              {descriptionExpanded ? 'Show less' : 'Show more'} 
              {#if descriptionExpanded}
                <ChevronUp class="h-3 w-3" />
              {:else}
                <ChevronDown class="h-3 w-3" />
              {/if}
            </button>
          {/if}
        </div>

      <section class="mt-4 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40" aria-label="Media metadata">
        <div class="flex gap-1 border-b border-base-300/80 p-2" role="tablist" aria-label="Metadata sections">
            <button
              type="button"
              role="tab"
              aria-selected={metaTab === 'details'}
              onclick={() => metaTab = 'details'}
              class={[
                'rounded-field px-4 py-2 text-xs font-semibold transition',
                metaTab === 'details'
                  ? 'bg-primary/15 text-primary'
                  : 'text-base-content/50 hover:bg-base-300/70 hover:text-base-content/80'
              ]}
          >
            Details
          </button>
            <button
              type="button"
              role="tab"
              aria-selected={metaTab === 'technical'}
              onclick={openTechnicalTab}
              class={[
                'rounded-field px-4 py-2 text-xs font-semibold transition',
                metaTab === 'technical'
                  ? 'bg-primary/15 text-primary'
                  : 'text-base-content/50 hover:bg-base-300/70 hover:text-base-content/80'
              ]}
          >
            Technical
          </button>
          </div>

          {#if metaTab === 'details'}
            <div class="space-y-5 p-5">
              {#if detailRows.length > 0}
              <dl class="grid grid-cols-1 gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
                  {#each detailRows as row (row.label)}
                    <div class="flex min-w-0 gap-2">
                      <dt class="w-32 shrink-0 text-base-content/50">{row.label}</dt>
                    <dd class="min-w-0 flex-1 truncate text-base-content/80">
                        {#if row.href}
                          <a
                            href={row.href}
                            target="_blank"
                            rel="noopener noreferrer"
                            class="text-primary hover:underline"
                        >
                          {row.value}
                        </a>
                        {:else}
                          {row.value}
                        {/if}
                      </dd>
                    </div>
                  {/each}
                </dl>
              {/if}

              {#if detail.series}
                <div>
                <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Series</h3>
                  <p class="mt-1.5 text-sm text-base-content/80">{seriesSummary(detail.series)}</p>
                </div>
              {/if}

              {#if detail.music}
                <div>
                <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Music</h3>
                  <p class="mt-1.5 text-sm text-base-content/80">{musicSummary(detail.music)}</p>
                </div>
              {/if}

              {#each [
              { label: 'Tags', values: detail.tags, prefix: '#', chip: 'bg-base-300/80 text-base-content/60' },
              { label: 'Categories', values: detail.categories, prefix: '', chip: 'bg-primary/10 text-primary' },
              { label: 'Genres', values: detail.genres, prefix: '', chip: 'bg-secondary/10 text-secondary' },
              { label: 'Creators', values: credits, prefix: '', chip: 'bg-base-300/80 text-base-content/60' },
              { label: 'Cast', values: detail.cast, prefix: '', chip: 'bg-base-300/80 text-base-content/60' },
              { label: 'Artists', values: detail.artists, prefix: '', chip: 'bg-base-300/80 text-base-content/60' },
              { label: 'Album artists', values: detail.albumArtists, prefix: '', chip: 'bg-base-300/80 text-base-content/60' }
              ] as group (group.label)}
                {#if group.values.length > 0}
                  <div>
                  <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">{group.label}</h3>
                    <div class="mt-1.5 flex flex-wrap gap-1.5">
                      {#each group.values as value}
                      {#if ['Creators', 'Cast', 'Artists', 'Album artists'].includes(group.label)}
                        <CreditLink name={value} platform={detail.account.platform} ownerId={detail.account.accountId}
                          artist={group.label === 'Artists' || group.label === 'Album artists'} />
                      {:else}
                        <span class={`rounded-full px-2.5 py-0.5 text-xs font-medium ${group.chip}`}>
                          {group.prefix}{value}
                        </span>
                      {/if}
                      {/each}
                    </div>
                  </div>
                {/if}
              {/each}

            </div>
          {:else}
            <div class="space-y-5 p-5">
              {#if technicalError}
                <p class="text-sm text-base-content/50">{technicalError}</p>
              {:else if !technical}
              <div class="flex justify-center py-4">
                <span class="loading loading-spinner loading-sm"></span>
              </div>
              {:else}
                {#if technical.format}
                <dl class="grid grid-cols-1 gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
                    <div class="flex gap-2">
                      <dt class="w-32 shrink-0 text-base-content/50">Container</dt>
                      <dd class="min-w-0 text-base-content/80">{technical.format.formatLongNames}</dd>
                    </div>
                    {#if formatTicks(technical.format.durationTicks)}
                      <div class="flex gap-2">
                        <dt class="w-32 shrink-0 text-base-content/50">Duration</dt>
                        <dd class="text-base-content/80">{formatTicks(technical.format.durationTicks)}</dd>
                      </div>
                    {/if}
                    {#if formatBitRate(technical.format.bitRate)}
                      <div class="flex gap-2">
                        <dt class="w-32 shrink-0 text-base-content/50">Overall bitrate</dt>
                        <dd class="text-base-content/80">{formatBitRate(technical.format.bitRate)}</dd>
                      </div>
                    {/if}
                    <div class="flex gap-2">
                      <dt class="w-32 shrink-0 text-base-content/50">Streams</dt>
                      <dd class="text-base-content/80">{technical.format.streamCount}</dd>
                    </div>
                  </dl>
                {/if}

                {#if technical.streams.length > 0}
                  <div>
                  <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Streams</h3>
                    <ul class="mt-2 space-y-2">
                      {#each technical.streams as stream}
                      <li class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 px-4 py-3">
                          <p class="flex flex-wrap items-center gap-2 text-xs">
                          <span class="rounded-full bg-base-300 px-2 py-0.5 font-semibold uppercase tracking-wide text-base-content/80">
                            {stream.streamType}
                          </span>
                            {#if stream.isPrimary}
                            <span class="rounded-full bg-primary/15 px-2 py-0.5 font-semibold text-primary">Primary</span>
                            {/if}
                          <span class="font-semibold text-base-content/80" title={stream.codecLongName}>{stream.codecName}</span>
                          </p>
                          {#if streamSummary(stream)}
                            <p class="mt-1 text-xs text-base-content/50">{streamSummary(stream)}</p>
                          {/if}
                        </li>
                      {/each}
                    </ul>
                  </div>
                {/if}

                {#if technical.chapters.length > 0}
                  <div>
                  <h3 class="text-xs font-bold uppercase tracking-[0.08em] text-base-content/50">Chapters</h3>
                    <ul class="mt-2 space-y-1">
                      {#each technical.chapters as chapter}
                        <li class="flex gap-3 text-sm">
                          <button
                            type="button"
                            class="w-16 shrink-0 rounded text-left font-mono text-xs leading-6 text-primary transition hover:text-primary hover:underline focus:outline-none focus:ring-2 focus:ring-primary/60"
                            title={`Jump to ${formatTicks(chapter.startTicks) ?? '0:00'}`}
                            onclick={() => seekToChapter(chapter.startTicks)}
                        >
                          {formatTicks(chapter.startTicks) ?? '0:00'}
                        </button>
                          <span class="min-w-0 truncate text-base-content/80">{chapter.title}</span>
                        </li>
                      {/each}
                    </ul>
                  </div>
                {/if}

                {#if !technical.format && technical.streams.length === 0 && technical.chapters.length === 0}
                  <p class="text-sm text-base-content/50">No technical metadata was archived for this video.</p>
                {/if}
              {/if}
            </div>
          {/if}
        </section>

        <section class="mt-8" aria-label="Comments">
        <h2 class="text-lg font-bold text-base-content">
          {commentTotal > 0 ? `${commentTotal} comments` : 'Comments'}
        </h2>

          {#if commentThreads.length === 0}
            <p class="mt-4 text-sm text-base-content/50">No comments were archived for this video.</p>
          {:else}
            <div class="mt-5 space-y-6">
              {#each commentThreads as comment (comment.commentId)}
                <WatchComment comment={comment} />
              {/each}
            </div>

          {/if}
        </section>
      {:else if !loadError}
      <div class="mt-10 flex justify-center">
        <span class="loading loading-spinner loading-sm"></span>
      </div>
      {/if}
    {/if}
  </section>

  <aside class={focusMode ? 'min-h-0' : ''} aria-label={chatAvailable ? 'Chat and up next' : 'Up next'}>
    {#if focusMode}
      <ChatReplayPanel
        mediaGuid={mediaGuid}
        positionSeconds={livePosition}
        heightPx={null}
        fillHeight
        onSeek={(seconds) => player?.seekTo(seconds)}
      />
    {:else}
      <div class="mb-5 flex flex-wrap gap-2" aria-label="Watch sidebar">
        {#if chatAvailable}
          <button type="button" class={['btn btn-sm', sidebarTab === 'chat' && 'btn-primary']}
            aria-pressed={sidebarTab === 'chat'} onclick={() => sidebarTab = 'chat'}>Chat</button>
        {/if}
        <button type="button" class={['btn btn-sm', sidebarTab === 'upNext' && 'btn-primary']}
          aria-pressed={sidebarTab === 'upNext'} onclick={() => sidebarTab = 'upNext'}>Up next</button>
        <button type="button" class={['btn btn-sm', sidebarTab === 'transcript' && 'btn-primary']}
          aria-pressed={sidebarTab === 'transcript'} onclick={() => sidebarTab = 'transcript'}>Transcript</button>
      </div>

      {#if userListId || platformListId}
        <div class="mb-6" hidden={sidebarTab !== 'upNext'}>
          {#key `${userListId ?? platformListId}`}
            <PlaylistPanel
              mediaGuid={mediaGuid}
              playlistId={userListId ?? platformListId ?? ''}
              kind={userListId ? 'user' : 'platform'}
              onEntriesChange={(guids) => {
                playlistEntriesFor = userListId ?? platformListId;
                playlistGuids = guids;
              }}
            />
          {/key}
        </div>
      {/if}

      {#if sidebarTab === 'chat' && chatAvailable}
        <ChatReplayPanel mediaGuid={mediaGuid} positionSeconds={livePosition} heightPx={sidebarHeightPx}
          onSeek={(seconds) => player?.seekTo(seconds)} />
      {:else if sidebarTab === 'transcript'}
        {#key mediaGuid}
          <TranscriptPanel tracks={captionTracksAvailable} onSeek={(seconds) => player?.seekTo(seconds)} />
        {/key}
      {:else}
    <div class="mb-5 flex items-center justify-between gap-3 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 px-4 py-3">
          <span class="text-sm font-semibold text-base-content/80">Autoplay</span>
          <input
            type="checkbox"
            class="toggle toggle-primary"
            bind:checked={autoplayEnabled}
            aria-label="Autoplay"
            title="Autoplay - play the next video when this one ends"
          />
        </div>

        <label class="mb-5 flex items-center gap-2 text-sm">
          <input type="checkbox" class="checkbox checkbox-sm" bind:checked={confirmNext} />
          Ask before playing the next video
        </label>

        <label class="mb-5 flex flex-wrap items-center justify-between gap-2 text-sm">
          Playback direction
          <select class="select select-sm" value={playbackPreferences.direction} onchange={(event) => {
            playbackPreferences.direction = event.currentTarget.value === 'reverse' ? 'reverse' : 'forward';
            savePlaybackPreferences();
            if (pendingNext) {
              cancelNext();
              void offerNext(mediaGuid);
            }
          }}>
            <option value="forward">Forward</option>
            <option value="reverse">Reverse</option>
          </select>
        </label>

        <h2 class="text-sm font-bold uppercase tracking-[0.08em] text-base-content/50">Up next</h2>
        <ul class="mt-4 space-y-4">
          {#each visibleUpNext as card (card.mediaGuid)}
            <li>
          <a href={`/watch/${card.mediaGuid}`} class="group flex gap-3 rounded-box focus-visible:outline-offset-4">
                <span
                  class={`relative block aspect-video w-40 shrink-0 overflow-hidden rounded-box bg-gradient-to-br ${accentFor(card.mediaGuid)} shadow-lg shadow-black/20`}
                >
              <span class="absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 text-xl font-black text-base-content/30">
                {initialsFor(card.account.accountName)}
              </span>
                  {#if thumbnailUrl(card)}
                    <img
                      src={thumbnailUrl(card)}
                      alt=""
                      loading="lazy"
                      decoding="async"
                      class="absolute inset-0 h-full w-full object-cover"
                      onerror={hideBrokenImage}
                    />
                  {/if}
                  {#if formatDuration(card.durationSeconds)}
                <span class="absolute bottom-1.5 right-1.5 rounded-field bg-neutral px-1.5 py-0.5 text-[10px] font-semibold text-neutral-content">
                  {formatDuration(card.durationSeconds)}
                </span>
                  {/if}
                </span>
                <span class="min-w-0">
              <span class="line-clamp-2 text-sm font-semibold leading-snug text-base-content/90 group-hover:text-base-content">
                {card.title}
              </span>
              <span class="mt-1 block truncate text-xs text-base-content/50">{card.account.accountName}</span>
                  {#if upNextMeta(card)}
                <span class="mt-0.5 block truncate text-xs text-base-content/40">{upNextMeta(card)}</span>
                  {/if}
                </span>
              </a>
            </li>
          {:else}
            <li class="text-sm text-base-content/40">Nothing else on the server yet.</li>
          {/each}
        </ul>
      {/if}
    {/if}
  </aside>

  <aside id="watch-session-queue" aria-label="Session queue" bind:this={queueDrawer}
    class="fixed inset-y-0 right-0 z-50 flex w-96 max-w-full flex-col overflow-y-auto border-l border-base-300 bg-base-100 p-4 shadow-xl"
    class:hidden={!queueOpen || focusMode}>
    {#if queueOpen && !focusMode}
      <div class="mb-3 flex justify-end">
        <button type="button" class="btn btn-sm btn-ghost" bind:this={queueClose}
          aria-label="Close session queue" onclick={toggleQueue}><X class="size-5" /></button>
      </div>
      <SessionQueue currentMediaGuid={mediaGuid} onChange={queueChanged} />
    {/if}
  </aside>
</div>
