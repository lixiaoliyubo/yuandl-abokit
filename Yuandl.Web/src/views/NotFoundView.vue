<script setup lang="ts">

import { useRouter } from 'vue-router'
defineOptions({ name: "not-found" });

const router = useRouter()
</script>

<template>
  <el-result icon="warning" title="404" sub-title="找不到该页面">
    <template #extra>
      <el-button type="primary" @click="router.push('/')">返回概览</el-button>
    </template>
  </el-result>
</template>
