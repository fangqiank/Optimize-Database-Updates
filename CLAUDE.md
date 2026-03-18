# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

PostgreSQL 批量更新性能测试项目 - 使用 Dapper + .NET 10 演示和对比不同的数据库批量更新策略。

## 常用命令

### 构建和运行
```bash
# 构建项目
dotnet build

# 运行基准测试
dotnet run --project OptimizeDatabaseUpdates

# 运行单个测试（需要修改 Program.cs 中的调用）
```

### 数据库初始化
连接到 PostgreSQL 数据库并执行以下 SQL（使用 psql 或其他客户端）：
```sql
-- 删除并重建数据库
DROP DATABASE IF EXISTS BulkUpdateDemo;
CREATE DATABASE BulkUpdateDemo;

-- 然后在 BulkUpdateDemo 数据库中执行建表和存储过程脚本
```

**重要**：存储过程 `reset_products_table()` 必须存在，用于重置测试数据。

## 架构说明

### 三层架构
```
Program.cs (入口 + DI配置)
    ↓
Services/BenchmarkService.cs (基准测试编排)
    ↓
Repositories/ProductRepository.cs (数据访问层)
    ↓
PostgreSQL (BulkUpdateDemo)
```

### 更新策略对比（按性能从低到高）
1. `UpdateSingleAsync` - 单条更新，每次独立连接
2. `UpdateNaiveAsync` - 循环调用单条更新
3. `UpdateWithDapperValuesAsync` - 使用 VALUES 子句构造
4. `UpdateWithUnnestAsync` - PostgreSQL UNNEST（推荐）
5. `UpdateWithUnnestBatchedAsync` - UNNEST 分批处理（超大数据集）

### 条件批量更新
- `UpdateCategoryDiscountAsync` - 按类别批量打折
- `UpdateByPriceRangeAsync` - 按价格范围更新

## 配置说明

`appsettings.json`：
- `ConnectionStrings:PostgresConnection` - PostgreSQL 连接字符串
- `BenchmarkSettings:RecordCount` - 基准测试记录数
- `BenchmarkSettings:BatchSizes` - 批次大小测试数组

## 性能优化要点

1. **UNNEST 是最优解** - 单次往返，参数打包传输
2. **PostgreSQL 参数限制约 65,535** - 超过需使用 `UpdateWithUnnestBatchedAsync`
3. **建议批次大小 5000-10000** - 在参数限制和内存之间平衡
4. **条件更新优先用单条 UPDATE** - WHERE 子句比 VALUES/UNNEST 更高效
5. **使用事务** - 保证数据一致性（当前代码未演示，实际应用应添加）

## 依赖关系

- Dapper 2.1.72 - 轻量级 ORM
- Npgsql 10.0.1 - PostgreSQL 驱动
- Microsoft.Extensions.* - DI、日志、配置
- BenchmarkDotNet 0.15.8 - 基准测试（已引入但未使用）
