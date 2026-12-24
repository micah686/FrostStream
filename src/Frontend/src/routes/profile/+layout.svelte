<script lang="ts">
  import SettingsLayout from '#lib/components/SettingsLayout.svelte';

  let { data, children } = $props();
</script>

<SettingsLayout {data} {children} />
