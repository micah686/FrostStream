<script lang="ts">
  let { name, color }: { name: string; color: string } = $props();
</script>

<span class="badge badge-sm max-w-full gap-1.5 border-base-300">
  <span class="size-2.5 shrink-0 rounded-full border border-base-content/25" style:background-color={color}></span>
  <span class="truncate">{name}</span>
</span>
