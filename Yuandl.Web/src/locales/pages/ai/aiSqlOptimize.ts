/**
 * aiSqlOptimize 词条 —— AI SQL 优化页。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: 'AI SQL 优化',
  subtitle: '贴 SQL 与表结构，得到问题清单、重写后的 SQL、索引建议与风险评估',
  sqlLabel: '待优化的 SQL',
  sqlPlaceholder: '粘贴 SQL（多条请分开，一次只优化一条最清楚）…',
  schemaLabel: '表结构 / 索引 / 执行计划（可选，强烈建议）',
  schemaPlaceholder: 'CREATE TABLE…、SHOW INDEX…、EXPLAIN 结果。没有表结构时，索引建议的可信度会明显下降',
  summaryLabel: '结论',
  issuesTitle: '问题清单',
  noIssues: '没有发现明显的性能问题',
  rewrittenTitle: '重写后的 SQL',
  noRewrite: '模型不建议重写这条 SQL（原因见下方风险提示）',
  copySql: '复制 SQL',
  indexesTitle: '索引建议',
  indexTable: '表',
  indexColumns: '列（按顺序）',
  indexType: '类型',
  indexReason: '理由',
  noIndexes: '暂无索引建议',
  risksTitle: '风险与回滚',
}

const en: PageMessages<typeof zh> = {
  title: 'AI SQL Optimizer',
  subtitle: 'Paste SQL plus DDL to get issues, a rewritten query, index suggestions and risk notes',
  sqlLabel: 'SQL to optimize',
  sqlPlaceholder: 'Paste your SQL (one statement at a time gives the clearest result)…',
  schemaLabel: 'DDL / indexes / plan (optional but recommended)',
  schemaPlaceholder: 'CREATE TABLE…, SHOW INDEX…, EXPLAIN output. Without DDL the index advice is much less reliable',
  summaryLabel: 'Assessment',
  issuesTitle: 'Issues',
  noIssues: 'No obvious performance issue found',
  rewrittenTitle: 'Rewritten SQL',
  noRewrite: 'The model does not recommend rewriting this query (see risks)',
  copySql: 'Copy SQL',
  indexesTitle: 'Index suggestions',
  indexTable: 'Table',
  indexColumns: 'Columns (in order)',
  indexType: 'Type',
  indexReason: 'Reason',
  noIndexes: 'No index suggestions',
  risksTitle: 'Risks & rollback',
}

export default { zh, en }
