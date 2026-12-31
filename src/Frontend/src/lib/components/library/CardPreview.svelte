<script lang="ts">
  let { mediaGuid }: { mediaGuid: string } = $props();
  let source = $state<string | null>(null);
  let playing = $state(false);

  $effect(() => {
    const url = `/api/media/watch/${encodeURIComponent(mediaGuid)}/preview`;
    const motion = matchMedia('(hover: hover) and (prefers-reduced-motion: no-preference)');
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout>;
    let objectUrl: string | undefined;
    source = null;
    playing = false;

    async function load(attempt: number) {
      try {
        const response = await fetch(attempt ? `${url}?prepare=false` : url, { signal: controller.signal });
        if (controller.signal.aborted) return;
        if (response.status === 202 && attempt < 5) {
          timer = setTimeout(() => void load(attempt + 1), 1500);
        } else if (response.ok && response.headers.get('content-type')?.startsWith('video/')) {
          const clip = await response.blob();
          if (controller.signal.aborted) return;
          objectUrl = URL.createObjectURL(clip);
          source = objectUrl;
        }
      } catch {
        // The still thumbnail stays visible when the preview is unavailable.
      }
    }

    const stop = () => {
      controller.abort();
      clearTimeout(timer);
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
    const onMotionChange = () => {
      if (!motion.matches) {
        stop();
        playing = false;
        source = null;
      }
    };
    if (motion.matches) timer = setTimeout(() => void load(0), 500);
    motion.addEventListener('change', onMotionChange);
    return () => {
      stop();
      motion.removeEventListener('change', onMotionChange);
    };
  });
</script>

{#if source}
  <!-- svelte-ignore a11y_media_has_caption -->
  <video src={source} autoplay muted loop playsinline aria-hidden="true"
    class={['pointer-events-none absolute inset-0 h-full w-full bg-black object-contain', !playing && 'opacity-0']}
    onplaying={() => playing = true} onerror={() => playing = false}></video>
{/if}
