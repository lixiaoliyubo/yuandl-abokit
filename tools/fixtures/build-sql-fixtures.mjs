// SQL 夹具生成器
//
// 输入里有大量换行 → 用**模板字符串写真实换行**（不要写成转义串，见 oracle-json-yaml 的教训）。
//
// 重新生成：node tools/fixtures/build-sql-fixtures.mjs

import { writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname, join } from 'node:path'

const here = dirname(fileURLToPath(import.meta.url))

const fixtures = [
  { name: 'simple-select', input: `select id, name from users` },
  {
    name: 'select-full',
    input: `select u.id, u.name, o.total from users u join orders o on u.id = o.user_id where u.age > 18 and o.status = 'paid' group by u.id, u.name having sum(o.total) > 100 order by o.total desc limit 10 offset 5;`,
  },
  {
    name: 'join-multi',
    input: `select * from a inner join b on a.id=b.a_id left join c on b.id=c.b_id right outer join d on c.id=d.c_id cross join e`,
  },
  {
    name: 'subquery',
    input: `select * from (select id from t where x in (select y from z)) sub where sub.id > 1`,
  },
  {
    name: 'insert',
    input: `insert into users (id, name, email) values (1, '张三', 'a@b.com'), (2, '李四', 'c@d.com');`,
  },
  {
    name: 'update',
    input: `update users set name = 'x', age = age + 1 where id in (1,2,3);`,
  },
  { name: 'delete', input: `delete from users where id = 1;` },
  {
    name: 'create-table',
    input: `create table if not exists users (id int primary key auto_increment, name varchar(50) not null, created_at datetime default current_timestamp);`,
  },
  {
    name: 'cte',
    input: `with cte as (select id from a), cte2 as (select id from b) select * from cte join cte2 on cte.id = cte2.id`,
  },
  { name: 'union', input: `select a from t1 union all select b from t2 union select c from t3` },
  {
    name: 'case-when',
    input: `select case when a > 1 then 'x' when a = 1 then 'y' else 'z' end as label from t`,
  },
  {
    name: 'functions',
    input: `select count(*), sum(x), avg(y), concat(first_name, ' ', last_name) as full_name, upper(city) from t group by city`,
  },
  {
    name: 'comments',
    input: `-- 头部注释
select id, /* 行内块注释 */ name
from users -- 尾部注释
/* 多行
   块注释 */
where id = 1;`,
  },
  { name: 'placeholders-question', input: `select * from t where a = ? and b = ? and c in (?, ?)` },
  { name: 'placeholders-named', input: `select * from t where a = :name and b = :other` },
  {
    name: 'placeholders-numbered',
    input: `select * from t where a = $1 and b = $2`,
  },
  {
    name: 'quoted-identifiers',
    input: `select "user"."id", "user"."name" from "user" where "user"."x" = 'a'`,
  },
  {
    name: 'mysql-backticks',
    input: 'select `id`, `name` from `users` where `age` > 1',
  },
  {
    name: 'tsql-brackets',
    input: `select [id], [name] from [dbo].[users] where [age] > 1`,
  },
  {
    name: 'window-function',
    input: `select id, row_number() over (partition by city order by created_at desc) as rn from users`,
  },
  {
    name: 'multiple-statements',
    input: `select 1; select 2; select 3;`,
  },
  {
    name: 'minified',
    input: `select a,b,c from t where a=1 and b=2 or c=3 order by a,b`,
  },
  {
    name: 'nested-parens',
    input: `select (((a + b) * (c - d)) / ((e + f) * g)) from t`,
  },
  { name: 'strings-with-keywords', input: `select 'select from where' as s, "a b" from t` },
  { name: 'operators', input: `select a <> b, a != b, a <= b, a >= b, a || b, a::int from t` },
  { name: 'lateral-json', input: `select j.value from t, lateral (select * from json_each(t.data)) j` },
  { name: 'empty-string', input: `` },
  { name: 'only-whitespace', input: `   \n\t  ` },
  { name: 'crlf', input: `select id\r\nfrom users\r\nwhere id = 1;\r\n` },
  {
    name: 'unicode',
    input: `select '中文', 'emoji 🎉', 'ünïcödé' from t where name = '张三'`,
  },
  { name: 'semicolon-only', input: `;` },
  { name: 'unbalanced-paren', input: `select * from (t` },
]

const broken = fixtures.filter((item) => item.input.includes('/n'))
if (broken.length > 0) {
  console.error('❌ 夹具自检失败，换行被改写：', broken.map((i) => i.name).join(', '))
  process.exit(1)
}

const seen = new Set()
const duplicated = fixtures.filter((item) => (seen.has(item.name) ? true : (seen.add(item.name), false)))
if (duplicated.length > 0) {
  console.error('❌ 夹具名称重复：', duplicated.map((i) => i.name).join(', '))
  process.exit(1)
}

writeFileSync(join(here, 'sql.fixtures.json'), JSON.stringify(fixtures, null, 2) + '\n')
console.log(`已生成 ${fixtures.length} 条 SQL 夹具，自检通过`)
