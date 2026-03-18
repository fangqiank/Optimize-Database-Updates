using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OptimizeDatabaseUpdates.Models;
using OptimizeDatabaseUpdates.Repositories;
using Spectre.Console;
using System.Diagnostics;

namespace OptimizeDatabaseUpdates.Services
{
    public class BenchmarkService(
        IProductRepository repository,
        IEfCoreProductRepository efCoreRepository,
        IConfiguration configuration
        )
    {
        // 测试结果记录
        private readonly List<BenchmarkResult> _results = new();

        private class BenchmarkResult
        {
            public string Category { get; set; } = string.Empty;
            public string TestName { get; set; } = string.Empty;
            public long ElapsedMs { get; set; }
            public double MemoryMB { get; set; }
            public int RecordCount { get; set; }
        }

        public async Task RunAllBenchmarksAsync()
        {
            var recordCount = configuration.GetValue<int>("BenchmarkSettings:RecordCount", 1000);
            var batchSizes = configuration.GetSection("BenchmarkSettings:BatchSizes")
                .Get<int[]>() ?? new[] { 100, 500, 1000 };

            AnsiConsole.Write(new Rule("[yellow]PostgreSQL 批量更新性能测试[/]").LeftJustified());
            AnsiConsole.WriteLine();

            // 显示配置信息
            var configPanel = new Panel($"""
                [cyan]数据库[/]: {GetDatabaseName()}
                [cyan]测试记录数[/]: {recordCount:N0}
                [cyan]批次大小[/]: {string.Join(", ", batchSizes)}
                """)
            {
                Header = new PanelHeader("[bold white]测试配置[/]"),
                Border = BoxBorder.Rounded,
                BorderStyle = Style.Parse("blue")
            };
            AnsiConsole.Write(configPanel);
            AnsiConsole.WriteLine();

            // 测试1：各种更新策略对比
            await CompareUpdateStrategiesAsync(recordCount);

            // 测试2：不同批次大小对比
            await CompareBatchSizesAsync(recordCount, batchSizes);

            // 测试3：条件批量更新测试
            await TestConditionalUpdatesAsync();

            // 测试4：参数限制测试
            await TestParameterLimitsAsync();

            // 显示总结报告
            await ShowSummaryReportAsync();
        }

        private async Task ShowSummaryReportAsync()
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[yellow]性能总结报告[/]").LeftJustified());
            AnsiConsole.WriteLine();

            // 更新策略对比表
            var strategyResults = _results.Where(r => r.Category == "更新策略").ToList();
            if (strategyResults.Any())
            {
                var table = new Table()
                    .Border(TableBorder.Rounded)
                    .BorderColor(Color.Cyan1)
                    .Title("[bold yellow]更新策略性能对比[/]")
                    .AddColumn("[bold]策略名称[/]")
                    .AddColumn("[bold]记录数[/]")
                    .AddColumn("[bold]耗时[/]")
                    .AddColumn("[bold]内存[/]")
                    .AddColumn("[bold]性能等级[/]");

                var fastest = strategyResults.Min(r => r.ElapsedMs);

                foreach (var result in strategyResults.OrderByDescending(r => r.ElapsedMs))
                {
                    var performanceColor = GetPerformanceColor(result.ElapsedMs, fastest);
                    var performanceLevel = GetPerformanceLevel(result.ElapsedMs, fastest);
                    var isFastest = result.ElapsedMs == fastest;

                    table.AddRow(
                        result.TestName,
                        $"[cyan]{result.RecordCount:N0}[/]",
                        $"[{performanceColor}]{result.ElapsedMs:N0} ms[/]",
                        $"[blue]{result.MemoryMB:F2} MB[/]",
                        isFastest ? $"[green bold]最快[/]" : $"[{performanceColor}]{performanceLevel}[/]"
                    );
                }

                AnsiConsole.Write(table);
                AnsiConsole.WriteLine();
            }

            // 批次大小对比表
            var batchResults = _results.Where(r => r.Category == "批次大小").ToList();
            if (batchResults.Any())
            {
                var batchTable = new Table()
                    .Border(TableBorder.Rounded)
                    .BorderColor(Color.Green1)
                    .Title("[bold yellow]批次大小性能对比[/]")
                    .AddColumn("[bold]批次大小[/]")
                    .AddColumn("[bold]耗时[/]")
                    .AddColumn("[bold]每秒处理[/]")
                    .AddColumn("[bold]内存[/]");

                foreach (var result in batchResults)
                {
                    var recordsPerSec = result.RecordCount * 1000.0 / result.ElapsedMs;
                    batchTable.AddRow(
                        $"[cyan]{result.TestName}[/]",
                        $"[green]{result.ElapsedMs:N0} ms[/]",
                        $"[yellow]{recordsPerSec:N0} 条/秒[/]",
                        $"[blue]{result.MemoryMB:F2} MB[/]"
                    );
                }

                AnsiConsole.Write(batchTable);
                AnsiConsole.WriteLine();
            }

            // 优化建议面板
            var tipsPanel = new Panel($"""
                [yellow]1.[/] [bold green]UNNEST[/] 是最优批量更新方式 - 单次往返，性能最佳
                [yellow]2.[/] PostgreSQL 参数限制约 [bold]65,535[/] - 超大数据需分批处理
                [yellow]3.[/] 推荐批次大小 [bold]5000-10000[/] - 在参数限制和内存之间平衡
                [yellow]4.[/] 条件更新优先用单条 [bold]UPDATE[/] 语句 - WHERE 子句更高效
                [yellow]5.[/] 使用 [bold]事务[/] 确保数据一致性
                [yellow]6.[/] 监控查询性能：[bold]EXPLAIN ANALYZE[/]

                [dim]性能提升：循环更新 → UNNEST 可提升 50-100 倍[/]
                """)
            {
                Header = new PanelHeader("[bold white]优化建议[/]"),
                Border = BoxBorder.Rounded,
                BorderStyle = Style.Parse("green")
            };
            AnsiConsole.Write(tipsPanel);
        }

        private string GetPerformanceColor(long elapsedMs, long fastestMs)
        {
            var ratio = (double)elapsedMs / fastestMs;
            return ratio switch
            {
                <= 1 => "green",
                <= 2 => "yellow",
                <= 5 => "orange3",
                _ => "red"
            };
        }

        private string GetPerformanceLevel(long elapsedMs, long fastestMs)
        {
            var ratio = (double)elapsedMs / fastestMs;
            return ratio switch
            {
                <= 1.5 => "优秀",
                <= 3 => "良好",
                <= 10 => "一般",
                _ => "较差"
            };
        }

        private async Task TestParameterLimitsAsync()
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[cyan]PostgreSQL 参数限制测试[/]").LeftJustified());
            AnsiConsole.WriteLine();

            var parameterLimits = new[] { 1000, 5000, 10000, 20000, 30000, 65535 };
            var limitTable = new Table()
                .Border(TableBorder.Simple)
                .BorderColor(Color.Grey)
                .AddColumn("[bold]参数数量[/]")
                .AddColumn("[bold]记录数[/]")
                .AddColumn("[bold]耗时[/]")
                .AddColumn("[bold]状态[/]");

            await AnsiConsole.Progress()
                .StartAsync(async ctx =>
                {
                    var task = ctx.AddTask("[green]参数限制测试[/]", maxValue: parameterLimits.Length);

                    foreach (var limit in parameterLimits.Where(l => l <= 65535))
                    {
                        try
                        {
                            var testProducts = await GenerateTestUpdatesAsync(limit / 9);

                            var stopwatch = Stopwatch.StartNew();
                            await repository.UpdateWithUnnestAsync(testProducts);
                            stopwatch.Stop();

                            limitTable.AddRow(
                                $"[cyan]{limit:N0}[/]",
                                $"[cyan]{testProducts.Count:N0}[/]",
                                $"[green]{stopwatch.ElapsedMilliseconds:N0} ms[/]",
                                "[green]成功[/]"
                            );
                        }
                        catch (Exception ex)
                        {
                            limitTable.AddRow(
                                $"[red]{limit:N0}[/]",
                                $"[red]-[/]",
                                $"[red]-[/]",
                                $"[red]失败: {Markup.Escape(ex.Message)}[/]"
                            );
                            break;
                        }

                        task.Increment(1);
                    }
                });

            AnsiConsole.Write(limitTable);
        }

        private async Task TestConditionalUpdatesAsync()
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[cyan]条件批量更新测试[/]").LeftJustified());
            AnsiConsole.WriteLine();

            var results = new List<(string name, long ms, int count)>();

            results.Add(await RunConditionalBenchmarkAsync("按类别批量更新 (Electronics, 10%折扣)", async () =>
            {
                return await repository.UpdateCategoryDiscountAsync("Electronics", 10);
            }));

            results.Add(await RunConditionalBenchmarkAsync("按价格范围更新 (100-200 -> 150)", async () =>
            {
                return await repository.UpdateByPriceRangeAsync(100, 200, 150);
            }));

            var table = new Table()
                .Border(TableBorder.Rounded)
                .BorderColor(Color.Blue)
                .AddColumn("[bold]更新类型[/]")
                .AddColumn("[bold]耗时[/]")
                .AddColumn("[bold]影响行数[/]");

            foreach (var (name, ms, count) in results)
            {
                table.AddRow(
                    $"[cyan]{name}[/]",
                    $"[green]{ms:N0} ms[/]",
                    $"[yellow]{count:N0}[/]"
                );
            }

            AnsiConsole.Write(table);
        }

        private async Task CompareBatchSizesAsync(int recordCount, int[] batchSizes)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[cyan]不同批次大小性能对比[/]").LeftJustified());
            AnsiConsole.WriteLine();

            var testProducts = await GenerateTestUpdatesAsync(recordCount);

            await AnsiConsole.Progress()
                .StartAsync(async ctx =>
                {
                    var task = ctx.AddTask("[green]批次大小测试[/]", maxValue: batchSizes.Length);

                    foreach (var batchSize in batchSizes)
                    {
                        await repository.ResetTestDataAsync();

                        var result = await RunBenchmarkAsync($"批次 {batchSize}", "批次大小", async () =>
                        {
                            await repository.UpdateWithUnnestBatchedAsync(
                                testProducts.Take(recordCount), batchSize);
                        }, recordCount);

                        _results.Add(result);

                        // 实时显示进度
                        var recordsPerSec = recordCount * 1000.0 / result.ElapsedMs;
                        AnsiConsole.MarkupLine($"   [dim]批次 {batchSize,5}:[/] [green]{result.ElapsedMs,5} ms[/] ([yellow]{recordsPerSec:N0} 条/秒[/])");

                        task.Increment(1);
                    }
                });
        }

        private async Task CompareUpdateStrategiesAsync(int recordCount)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[cyan]更新策略对比测试[/]").LeftJustified());
            AnsiConsole.WriteLine();

            var testProducts = await GenerateTestUpdatesAsync(recordCount);
            var smallBatch = testProducts.Take(100).ToList();
            var mediumBatch = testProducts.Take(1000).ToList();

            await repository.ResetTestDataAsync();

            // 单条更新
            var result1 = await RunBenchmarkAsync("单条更新", "更新策略", async () =>
            {
                foreach (var product in smallBatch)
                {
                    await repository.UpdateSingleAsync(product);
                }
            }, 100);
            _results.Add(result1);
            ShowBenchmarkProgress("单条更新", result1.ElapsedMs);

            await repository.ResetTestDataAsync();

            // 测试2：EF Core 自动批处理 (SaveChanges)
            var result2 = await RunBenchmarkAsync("EF Core 自动批处理", "更新策略", async () =>
            {
                await efCoreRepository.UpdateWithEfCoreBatchingAsync(mediumBatch);
            }, 1000);
            _results.Add(result2);
            ShowBenchmarkProgress("EF Core 自动批处理", result2.ElapsedMs);

            // 重置数据
            await repository.ResetTestDataAsync();

            // 测试3：EF Core ExecuteUpdate (无实体加载)
            var result3 = await RunBenchmarkAsync("EF Core ExecuteUpdate", "更新策略", async () =>
            {
                await efCoreRepository.UpdateWithEfCoreExecuteUpdateAsync(mediumBatch);
            }, 1000);
            _results.Add(result3);
            ShowBenchmarkProgress("EF Core ExecuteUpdate", result3.ElapsedMs);

            // 重置数据
            await repository.ResetTestDataAsync();

            // 测试9：EF Core ExecuteUpdate (使用 Dictionary 映射)
            var result9 = await RunBenchmarkAsync("EF Core ExecuteUpdate With Map", "更新策略", async () =>
            {
                await efCoreRepository.BulkUpdateProductsWithMapAsync(mediumBatch);
            }, 1000);
            _results.Add(result9);
            ShowBenchmarkProgress("EF Core ExecuteUpdate With Map", result9.ElapsedMs);

            // 重置数据
            await repository.ResetTestDataAsync();

            // 测试4：EF Core 原始 SQL
            var result4 = await RunBenchmarkAsync("EF Core RawSQL", "更新策略", async () =>
            {
                await efCoreRepository.UpdateWithEfCoreRawSqlAsync(mediumBatch);
            }, 1000);
            _results.Add(result4);
            ShowBenchmarkProgress("EF Core RawSQL", result4.ElapsedMs);

            // 重置数据
            await repository.ResetTestDataAsync();

            // 循环更新
            var result5 = await RunBenchmarkAsync("循环更新 (Naive)", "更新策略", async () =>
            {
                await repository.UpdateNaiveAsync(testProducts.Take(500));
            }, 500);
            _results.Add(result5);
            ShowBenchmarkProgress("循环更新", result5.ElapsedMs);

            await repository.ResetTestDataAsync();

            // Dapper VALUES
            var result6 = await RunBenchmarkAsync("Dapper VALUES", "更新策略", async () =>
            {
                await repository.UpdateWithDapperValuesAsync(mediumBatch);
            }, 1000);
            _results.Add(result6);
            ShowBenchmarkProgress("Dapper VALUES", result6.ElapsedMs);

            await repository.ResetTestDataAsync();

            // PostgreSQL UNNEST
            var result7 = await RunBenchmarkAsync("PostgreSQL UNNEST", "更新策略", async () =>
            {
                await repository.UpdateWithUnnestAsync(mediumBatch);
            }, 1000);
            _results.Add(result7);
            ShowBenchmarkProgress("UNNEST", result7.ElapsedMs);

            await repository.ResetTestDataAsync();

            // UNNEST 分批处理
            var result8 = await RunBenchmarkAsync("UNNEST 分批处理", "更新策略", async () =>
            {
                await repository.UpdateWithUnnestBatchedAsync(testProducts.Take(10000), 2000);
            }, 10000);
            _results.Add(result8);
            ShowBenchmarkProgress("UNNEST 分批", result8.ElapsedMs);
        }

        private void ShowBenchmarkProgress(string name, long elapsedMs)
        {
            var color = elapsedMs switch
            {
                < 100 => "green",
                < 500 => "yellow",
                < 2000 => "orange3",
                _ => "red"
            };
            var consoleColor = color switch
            {
                "green" => ConsoleColor.Green,
                "yellow" => ConsoleColor.Yellow,
                "orange3" => ConsoleColor.DarkYellow,
                _ => ConsoleColor.Red
            };

            // 使用原始的 Write + Colors 避免标记解析问题
            Console.Write("   [");
            Console.ForegroundColor = consoleColor;
            Console.Write($"{elapsedMs,5} ms");
            Console.ResetColor();
            Console.Write("] ");
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine(name);
            Console.ResetColor();
        }

        private async Task<BenchmarkResult> RunBenchmarkAsync(
            string testName,
            string category,
            Func<Task> testAction,
            int? recordCount = null)
        {
            // 预热：使用小数据集预热JIT和缓存
            // 不重置数据，直接进行实际测试（测试热缓存性能）
            await testAction();

            // 短暂等待，确保上一个操作的写入完成
            await Task.Delay(50);

            var stopwatch = Stopwatch.StartNew();
            var memoryBefore = GC.GetTotalMemory(true);

            await testAction();

            var memoryAfter = GC.GetTotalMemory(true);
            stopwatch.Stop();

            return new BenchmarkResult
            {
                Category = category,
                TestName = testName,
                ElapsedMs = stopwatch.ElapsedMilliseconds,
                MemoryMB = (memoryAfter - memoryBefore) / 1024.0 / 1024.0,
                RecordCount = recordCount ?? 0
            };
        }

        private async Task<(string name, long ms, int count)> RunConditionalBenchmarkAsync(
            string testName,
            Func<Task<int>> testAction)
        {
            // 预热
            var count = await testAction();
            await repository.ResetTestDataAsync();

            var stopwatch = Stopwatch.StartNew();
            count = await testAction();
            stopwatch.Stop();

            return (testName, stopwatch.ElapsedMilliseconds, count);
        }

        private async Task<List<Product>> GenerateTestUpdatesAsync(int recordCount)
        {
            var products = (await repository.GetAllAsync()).Take(recordCount).ToList();
            var random = new Random(42);
            foreach (var product in products)
            {
                product.Price += random.Next(-10, 10);
                product.StockQuantity += random.Next(-5, 5);
                product.DiscountPrice = random.NextDouble() > 0.5 ? product.Price * 0.8m : null;
                product.LastUpdated = DateTime.UtcNow;
            }

            return products;
        }

        private string GetDatabaseName()
        {
            var connStr = configuration.GetConnectionString("PostgresConnection") ?? "";
            var match = System.Text.RegularExpressions.Regex.Match(connStr, @"Database=([^;]+)");
            return match.Success ? match.Groups[1].Value : "未知";
        }
    }
}
