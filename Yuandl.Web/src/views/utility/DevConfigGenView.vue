<script setup lang="ts">
/**
 * .gitignore / .editorconfig 生成器 —— 纯前端，生成逻辑全在 `utils/devConfigTemplates.ts`。
 *
 * 版式说明：两个文件**不同时显示**，用分段按钮切换单个编辑器。
 * 理由：两份配置各占十几行，并排会让每边都只剩几行可视高度，
 * 还不如切换着看 —— 反正用户一次只保存一个文件。
 *
 * 🔴 输出区是**只读**的：内容由参数即时推导，允许就地编辑就会出现
 *    「改了参数 → 输出被覆盖」和「改了输出 → 与参数不符」两种反向问题。
 *    要微调请复制出去改（提示语已写在输出区标题旁）。
 */
import { computed, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import {
  DEFAULT_EDITOR_CONFIG,
  GITIGNORE_GROUPS,
  generateEditorConfig,
  generateGitignore,
  validateEditorConfig,
  validateGitignore,
} from '@/utils/devConfigTemplates'
import type {
  DevConfigIssue,
  EditorCharset,
  EditorConfigOptions,
  EditorEndOfLine,
  GitignoreStack,
} from '@/utils/devConfigTemplates'
import { CopyDocument, DocumentChecked } from '@element-plus/icons-vue'
import { pickSave, writeText, copyText } from '@/api/web'

defineOptions({ name: 'utility-dev-config-gen' })

const { t } = useI18n()

/** 当前编辑的目标文件 */
type FileKind = 'gitignore' | 'editorconfig'

/** 默认勾选：一个前端项目最常用的三组 */
const stacks = ref<GitignoreStack[]>(['node', 'vue', 'dotnet'])

/** 自定义规则（textarea 原文） */
const custom = ref('')

/** `.editorconfig` 参数（就地编辑） */
const editor = reactive<EditorConfigOptions>({ ...DEFAULT_EDITOR_CONFIG })

/** 输出区显示哪个文件 */
const active = ref<FileKind>('gitignore')

/** 换行符下拉项（值是 editorconfig 的字面量，不翻译） */
const EOL_OPTIONS: EditorEndOfLine[] = ['lf', 'crlf', 'cr']

/** 字符集下拉项（同上，都是规范字面量） */
const CHARSET_OPTIONS: EditorCharset[] = ['utf-8', 'utf-8-bom', 'latin1', 'utf-16be']

/** 问题码 → 词条键 */
const ISSUE_KEYS: Record<string, string> = {
  empty: 'issueEmpty',
  negateEmpty: 'issueNegateEmpty',
  negateBeforeIgnore: 'issueNegateBeforeIgnore',
  indentSize: 'issueIndentSize',
  maxLineLength: 'issueMaxLineLength',
}

/** 生成结果 */
const output = computed(() =>
  active.value === 'gitignore'
    ? generateGitignore({ stacks: stacks.value, custom: custom.value })
    : generateEditorConfig(editor),
)

/** 当前文件的问题列表 */
const issues = computed<DevConfigIssue[]>(() =>
  active.value === 'gitignore'
    ? validateGitignore({ stacks: stacks.value, custom: custom.value })
    : validateEditorConfig(editor),
)

/** 把问题码翻成当前语言的文案 */
function issueText(issue: DevConfigIssue): string {
  const key = ISSUE_KEYS[issue.code] ?? 'issueTitle'
  return t(`pages.devConfigGen.${key}`, { detail: issue.detail ?? '' })
}

/** 复制生成结果 */
async function copy(): Promise<void> {
  try {
    await copyText(output.value)
    ElMessage.success(t('pages.devConfigGen.copied'))
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.devConfigGen.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 保存到磁盘（桌面端走宿主另存对话框） */
async function save(): Promise<void> {
  if (!isHostAvailable()) {
    ElMessage.warning(t('pages.devConfigGen.hostUnavailable'))
    return
  }

  const isGitignore = active.value === 'gitignore'

  try {
    const picked = await pickSave({
      title: t(
        isGitignore
          ? 'pages.devConfigGen.saveTitleGitignore'
          : 'pages.devConfigGen.saveTitleEditor',
      ),
      fileName: isGitignore ? '.gitignore' : '.editorconfig',
      filter: t('pages.devConfigGen.filterAll'),
    })
    if (!picked?.item) {
      return
    }

    await writeText(picked.item, output.value)
    ElMessage.success(t('pages.devConfigGen.saved', { path: picked.item.path }))
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.devConfigGen.saveFailed', { msg: formatHostError(error) }),
    )
  }
}
</script>

<template>
  <div class="dev-config-page">
    <el-card shadow="never" class="panel">
      <div class="panel-grid">
        <!-- .gitignore 参数 -->
        <div class="col">
          <div class="section-title">{{ t('pages.devConfigGen.sectionGitignore') }}</div>

          <div class="label">{{ t('pages.devConfigGen.stacksLabel') }}</div>
          <el-checkbox-group v-model="stacks" size="small" class="stack-group">
            <el-checkbox
              v-for="group in GITIGNORE_GROUPS"
              :key="group.id"
              :value="group.id"
            >
              {{ group.title }}
            </el-checkbox>
          </el-checkbox-group>
          <div class="hint">{{ t('pages.devConfigGen.stacksHint') }}</div>

          <div class="label gap-top">{{ t('pages.devConfigGen.customLabel') }}</div>
          <el-input
            v-model="custom"
            type="textarea"
            :rows="5"
            resize="vertical"
            :placeholder="t('pages.devConfigGen.customPlaceholder')"
            class="custom-input"
          />
          <div class="hint">{{ t('pages.devConfigGen.customHint') }}</div>
        </div>

        <!-- .editorconfig 参数 -->
        <div class="col">
          <div class="section-title">{{ t('pages.devConfigGen.sectionEditor') }}</div>

          <div class="field-row">
            <el-switch v-model="editor.root" />
            <span class="label">{{ t('pages.devConfigGen.root') }}</span>
          </div>
          <div class="hint">{{ t('pages.devConfigGen.rootHint') }}</div>

          <div class="field-row gap-top">
            <span class="label">{{ t('pages.devConfigGen.indentStyle') }}</span>
            <el-radio-group v-model="editor.indentStyle" size="small">
              <el-radio-button value="space">
                {{ t('pages.devConfigGen.indentSpace') }}
              </el-radio-button>
              <el-radio-button value="tab">
                {{ t('pages.devConfigGen.indentTab') }}
              </el-radio-button>
            </el-radio-group>
            <span class="label">{{ t('pages.devConfigGen.indentSize') }}</span>
            <el-input-number
              v-model="editor.indentSize"
              :min="1"
              :max="8"
              :step="1"
              size="small"
              controls-position="right"
              class="num"
            />
          </div>

          <div class="field-row">
            <span class="label">{{ t('pages.devConfigGen.endOfLine') }}</span>
            <el-select v-model="editor.endOfLine" size="small" class="sel">
              <el-option v-for="item in EOL_OPTIONS" :key="item" :label="item" :value="item" />
            </el-select>
            <span class="label">{{ t('pages.devConfigGen.charset') }}</span>
            <el-select v-model="editor.charset" size="small" class="sel-wide">
              <el-option
                v-for="item in CHARSET_OPTIONS"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </div>

          <div class="field-row">
            <el-checkbox v-model="editor.trimTrailingWhitespace">
              {{ t('pages.devConfigGen.trimTrailing') }}
            </el-checkbox>
            <el-checkbox v-model="editor.insertFinalNewline">
              {{ t('pages.devConfigGen.finalNewline') }}
            </el-checkbox>
          </div>
          <div class="hint">{{ t('pages.devConfigGen.trimTrailingHint') }}</div>

          <div class="field-row">
            <span class="label">{{ t('pages.devConfigGen.maxLineLength') }}</span>
            <el-input-number
              v-model="editor.maxLineLength"
              :min="0"
              :max="500"
              :step="10"
              size="small"
              controls-position="right"
              class="num"
            />
          </div>
          <div class="hint">{{ t('pages.devConfigGen.maxLineLengthHint') }}</div>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="out-card">
      <template #header>
        <div class="out-head">
          <el-radio-group v-model="active" size="small">
            <el-radio-button value="gitignore">
              {{ t('pages.devConfigGen.tabGitignore') }}
            </el-radio-button>
            <el-radio-button value="editorconfig">
              {{ t('pages.devConfigGen.tabEditor') }}
            </el-radio-button>
          </el-radio-group>
          <span class="out-hint">{{ t('pages.devConfigGen.outputHint') }}</span>
          <div class="out-actions">
            <el-button size="small" :disabled="output.length === 0" :icon="CopyDocument" @click="copy">
              {{ t('pages.devConfigGen.copy') }}
            </el-button>
            <el-button
              type="primary"
              size="small"
              :disabled="output.length === 0"
              :icon="DocumentChecked"
              @click="save"
            >
              {{ t('pages.devConfigGen.save') }}
            </el-button>
          </div>
        </div>
      </template>

      <el-alert
        v-if="issues.length > 0"
        type="warning"
        :closable="false"
        show-icon
        class="issues"
        :title="t('pages.devConfigGen.issueTitle')"
      >
        <ul class="issue-list">
          <li v-for="(issue, index) in issues" :key="index">{{ issueText(issue) }}</li>
        </ul>
      </el-alert>

      <el-empty
        v-if="output.length === 0"
        :description="t('pages.devConfigGen.emptyOutput')"
        :image-size="72"
        class="empty"
      />
      <div v-else class="editor-wrap">
        <CodeEditor :model-value="output" :language="null" readonly />
      </div>
    </el-card>

    <div class="note">
      <span class="note-title">{{ t('pages.devConfigGen.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.devConfigGen.noteMerge') }}</li>
        <li>{{ t('pages.devConfigGen.noteNegate') }}</li>
        <li>{{ t('pages.devConfigGen.noteMarkdown') }}</li>
        <li>{{ t('pages.devConfigGen.noteRoot') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.dev-config-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;
  max-height: 46vh;
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
    padding: 6px 16px 12px;
  }
}

.panel-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(320px, 1fr));
  gap: 4px 28px;
}

.col {
  min-width: 0;
  padding: 8px 0;
}

.section-title {
  margin-bottom: 10px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.field-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 12px;
  margin-top: 8px;
}

.gap-top {
  margin-top: 12px;
}

.stack-group {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 14px;
  margin-top: 6px;
}

.custom-input {
  margin-top: 6px;

  :deep(.el-textarea__inner) {
    font-family: var(--yd-font-mono);
    font-size: var(--yd-font-xs);
  }
}

.hint {
  margin-top: 4px;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.num {
  width: 104px;
}

.sel {
  width: 92px;
}

.sel-wide {
  width: 128px;
}

.out-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__header) {
    padding: 8px 16px;
  }

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 8px 16px 12px;
  }
}

.out-head {
  display: flex;
  align-items: center;
  gap: 12px;
}

.out-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.out-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.issues {
  flex-shrink: 0;
  margin-bottom: 8px;
}

.issue-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.empty {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  justify-content: center;
}

.editor-wrap {
  flex: 1;
  min-height: 140px;
  min-width: 0;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
