// 【模块】src/Yuandl.Services/DatabaseSync/AopConfig.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using SqlSugar;
using Yuandl.Common.Helper;

namespace Yuandl.Services.DatabaseSync;

/// <summary>
/// SqlSugar AOP 配置（SQL 日志、跨库函数改写、行级数据填充）。
/// </summary>
/// <remarks>
/// <para>
/// <c>OnExecutingChangeSql</c> 按 DbType 改写
/// <c>getdate()</c> / <c>now()</c> 的规则
/// （跨库同步时同一条 SQL 要在两端都能跑）。
/// </para>
/// </remarks>
public class AopConfig
{
    /// <summary>
    /// 为 SqlSugar 客户端挂上 AOP 处理链。
    /// </summary>
    /// <param name="db">要配置的 SqlSugar 客户端。</param>
    public static void SetDbAop(SqlSugarClient db)
    {
        db.Aop.OnLogExecuted = (sql, pars) =>//SQL执行完
        {
            //执行时间超过1秒
            if (db.Ado.SqlExecutionTime.TotalSeconds > 1)
            {
                //代码CS文件名
                var fileName = db.Ado.SqlStackTrace.FirstFileName;
                //代码行数
                var fileLine = db.Ado.SqlStackTrace.FirstLine;
                //方法名
                var FirstMethodName = db.Ado.SqlStackTrace.FirstMethodName;
                //db.Ado.SqlStackTrace.MyStackTraceList[1].xxx 获取上层方法的信息
            }
            //执行完了可以输出SQL执行时间 (OnLogExecutedDelegate)
        };
        db.Aop.OnLogExecuting = (sql, pars) => //SQL执行前
        {
            sql = GetSqlString(sql, pars);
            DbSyncLog.Debug(sql);
        };
        db.Aop.OnError = (ex) =>//SQL报错
        {
            string sql = GetSqlString(ex.Sql, (SugarParameter[])ex.Parametres);
            DbSyncLog.Error($"SQL报错：{ex.Message}{Environment.NewLine}{sql}{Environment.NewLine}");
        };
        db.Aop.OnExecutingChangeSql = (sql, pars) => //可以修改SQL和参数的值
        {
            switch (db.CurrentConnectionConfig.DbType)
            {
                case DbType.MySql:
                    sql = sql.Replace("getdate()", "now()");
                    break;
                case DbType.SqlServer:
                    sql = sql.Replace("now()", "getdate()");
                    break;
                case DbType.Sqlite:
                    sql = sql.Replace("now()", "DATETIME('now')");
                    break;
                case DbType.Oracle:
                    sql = sql.Replace("now()", "SYSDATE");
                    break;
                default:
                    break;
            }
            return new KeyValuePair<string, SugarParameter[]>(sql, pars);
        };
        db.Aop.OnDiffLogEvent = it =>
        {
            //操作前记录  包含： 字段描述 列名 值 表名 表描述
            var editBeforeData = it.BeforeData;//插入 Before 为 null，数据此时尚未入库
                                               //操作后记录   包含： 字段描述 列名 值  表名 表描述
            var editAfterData = it.AfterData;
            var sql = it.Sql;
            var parameter = it.Parameters;
            var data = it.BusinessData;//这边会显示你传进来的对象
            var time = it.Time;
            var diffType = it.DiffType;//enum insert 、update and delete
            //Write logic
        };
        db.Aop.DataExecuting = (oldValue, entityInfo) =>
        {
            /*** 删除生效 （只有行级事件） ***/
            if (entityInfo.OperationType == DataFilterType.DeleteByObject)
            {
                //entityInfo.EntityValue 拿到所有实体对象
            }

            /*** 插入生效 （只有行级事件） ***/
            if (entityInfo.OperationType == DataFilterType.InsertByObject)
            {
                // 主键(long类型)且没有值的---赋值雪花id
                if (entityInfo.EntityColumnInfo.IsPrimarykey && entityInfo.EntityColumnInfo.PropertyInfo.PropertyType == typeof(long))
                {
                    var id = entityInfo.EntityColumnInfo.PropertyInfo.GetValue(entityInfo.EntityValue);
                    if (id == null || (long)id == 0)
                        entityInfo.SetValue(SnowFlakeSingle.Instance.NextId());
                }
                if (entityInfo.PropertyName == "b_id")
                {
                    var b_id = entityInfo.EntityColumnInfo.PropertyInfo.GetValue(entityInfo.EntityValue);
                    if (b_id == null || b_id.ToString()!.Length == 0)
                        entityInfo.SetValue(Guid.NewGuid().ToString());
                }
                if (entityInfo.PropertyName == "create_time")
                {
                    entityInfo.SetValue(DateTime.Now);
                }
            }
            /*** 更新生效 （只有行级事件） ***/
            if (entityInfo.OperationType == DataFilterType.UpdateByObject)
            {
                if (entityInfo.PropertyName == "modify_time")
                    entityInfo.SetValue(DateTime.Now);
            }
            if (entityInfo.PropertyName == "ver")
                entityInfo.SetValue(new Random().Next(111111111, 999999999));

            /*** 行级别事件 ：更新一条记录只进一次 ***/
            if (entityInfo.EntityColumnInfo.IsPrimarykey)
            {
                //entityInfo.EntityValue 拿到单条实体对象
            }
        };
    }

    /// <summary>
    /// 把 SqlSugar 参数化 SQL 还原成可读文本（字符串与日期值加单引号）。
    /// </summary>
    /// <param name="sql">参数化 SQL 模板。</param>
    /// <param name="pars">参数集合；为 <c>null</c> 时原样返回。</param>
    /// <returns>替换过参数值的 SQL 文本，仅用于日志展示。</returns>
    private static string GetSqlString(string sql, SugarParameter[] pars)
    {
        if (pars != null)
        {
            foreach (var it in pars)
            {
                if (it.DbType == System.Data.DbType.String || it.DbType == System.Data.DbType.Date || it.DbType == System.Data.DbType.DateTime || it.DbType == System.Data.DbType.DateTime2)
                {
                    sql = sql.Replace(it.ParameterName, "'" + it.Value?.ObjToString() + "'");
                }
                else
                {
                    sql = sql.Replace(it.ParameterName, it.Value?.ObjToString());
                }
            }
        }
        return sql;
    }
}
