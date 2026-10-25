<script setup lang="ts">

import { useRouter } from 'vue-router'
defineOptions({ name: "not-found" });

const router = useRouter()
</script>

<template>
  <el-result icon="warning" :title="$t('pages.notFound.title')" :sub-title="$t('pages.notFound.subtitle')">
    <template #extra>
      <el-button type="primary" @click="router.push('/')">{{ $t('pages.notFound.backHome') }}</el-button>
    </template>
  </el-result>
</template>
