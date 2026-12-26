<script lang="ts">
  import { translate } from '#lib/household.js';
  const t = (key:string)=>translate(page.data.preferences?.language,key);
  import { page } from '$app/state';
  import { onMount,tick } from 'svelte';
  import { social,captions,type Room } from '#lib/household.js';
  let room = $state<Room>();
  let video = $state<HTMLVideoElement>();
  let text = $state('');
  let notice = $state('');
  let tracks = $state<Awaited<ReturnType<typeof captions>>>([]);
  let invite = $state('');
  let active = true;
  let applying = false;
  let pending = Promise.resolve();
  const media = $derived(page.url.searchParams.get('media') ?? '');
  const code = $derived(page.url.searchParams.get('code') ?? '');
  function sync(action='sync',input:Record<string,unknown>={}) {
    pending=pending.then(async()=>{
      if(!active) return;
      try {
        const data=await social(action,{code,media,...input});
        if(!active) return;
        if(action==='close'){ location.href='/household';return; }
        if(!data.room) throw new Error('Room unavailable.');
        const first=!room;
        room=data.room;
        if(!video || (!first && room.host)) return;
        await tick();
        applying=true;
        video.playbackRate=room.speed;
        if(Math.abs(video.currentTime-room.position)>1) video.currentTime=room.position;
        if(!room.playing) video.pause();
        else if(video.paused) {
          try { await video.play(); notice=''; } catch { notice='Press play to join playback.'; }
        }
      } catch(e) {
        active=false;
        video?.pause();
        room=undefined;
        notice=(e as Error).message;
      } finally {applying=false;}
    });
    return pending;
  }
  function control(){
    if(room?.host && video && !applying && active)
      void sync('control',{position:video.currentTime,playing:!video.paused,speed:video.playbackRate});
  }
  onMount(()=>{
    active=true;
    invite=location.href;
    void captions(media).then(value=>tracks=value).catch(()=>{});
    let timer:ReturnType<typeof setTimeout>;
    async function poll(){ await sync(); if(active) timer=setTimeout(poll,1500); }
    void poll();
    return ()=>{active=false;clearTimeout(timer);};
  });
</script>
<svelte:head><title>Watch Together · FrostStream</title></svelte:head>
<h1 class="text-2xl font-bold">{t('Watch Together')}</h1>
<p class="my-3" role="status">{notice || (room?.host?'You control playback.':'The host controls playback. Volume and captions stay local.')}</p>
<div class="grid gap-5 lg:grid-cols-[1fr_20rem]">
  <div class="min-w-0 space-y-4">
    <!-- svelte-ignore a11y_media_has_caption (available caption tracks are rendered dynamically) -->
    <video class="aspect-video w-full rounded-xl bg-black" bind:this={video} controls playsinline
      src={room?'/api/media/watch/'+media:undefined}
      onplay={control} onpause={control} onseeked={control} onratechange={control} onended={control}>
      {#each tracks.filter(x=>x.renderer==='native') as track}
        <track kind="captions" src={track.url} srclang={track.languageCode} label={track.name||track.languageCode}/>
      {/each}
    </video>
    {#if room}
      <label>Invite authorized viewers<input class="input w-full" readonly value={invite} onclick={e=>e.currentTarget.select()}/></label>
      <div class="flex gap-3">
        <a class="btn" href="/household">{t('Leave')}</a>
        {#if room.host}<button class="btn btn-error" onclick={()=>sync('close')}>{t('Close room')}</button>{/if}
      </div>
    {/if}
  </div>
  {#if room}
    <aside class="space-y-4 rounded-xl border border-base-300 p-4">
      <h2 class="font-bold">In this room · {room.people.length}</h2>
      <p>{room.people.join(', ')}</p>
      <h2 class="font-bold">{t('Room chat')}</h2>
      <div class="h-72 space-y-2 overflow-auto break-words" role="log">
        {#each room.chat as line}<p><strong>{line.name}</strong> {line.text}</p>{/each}
      </div>
      <form class="flex gap-2" onsubmit={e=>{e.preventDefault();if(text.trim()){void sync('chat',{text});text='';}}}>
        <input class="input min-w-0" aria-label="Room message" maxlength="500" bind:value={text}/>
        <button class="btn btn-primary">{t('Send')}</button>
      </form>
    </aside>
  {/if}
</div>
