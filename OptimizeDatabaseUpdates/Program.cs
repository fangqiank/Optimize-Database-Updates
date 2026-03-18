using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OptimizeDatabaseUpdates.Data;
using OptimizeDatabaseUpdates.Repositories;
using OptimizeDatabaseUpdates.Services;
using Spectre.Console;

class Program
{
    static async Task Main()
    {
        // 设置控制台输出编码
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false)
            .Build();

        var connectionString = configuration.GetConnectionString("PostgresConnection")
            ?? throw new InvalidOperationException("Connection string not found");

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.Configure<BulkUpdateConfiguration>(
            configuration.GetSection("BulkUpdateSettings"));
        services.AddSingleton(_ => new BulkUpdateConfiguration());

        services.AddSingleton<IProductRepository, ProductRepository>();

        services.AddDbContext<AppDbContext>(options =>
        {
            options.UseNpgsql(connectionString, npgsqlOptions =>
            {
                npgsqlOptions.CommandTimeout(60);
                npgsqlOptions.EnableRetryOnFailure(3);
                npgsqlOptions.MaxBatchSize(100); // EF Core 批处理大小
            });
        });

        // 注册 EF Core 仓库
        services.AddSingleton<IEfCoreProductRepository, EfCoreProductRepository>();

        services.AddLogging(builder =>
        {
            builder.AddConsole();
            builder.SetMinimumLevel(LogLevel.Warning);
        });
        services.AddSingleton<BenchmarkService>();

        var serviceProvider = services.BuildServiceProvider();
        var benchmarkService = serviceProvider.GetRequiredService<BenchmarkService>();
        var logger = serviceProvider.GetRequiredService<ILogger<Program>>();

        // 显示标题
        ShowHeader();

        try
        {
            // 确保数据库已创建
            using var scope = serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await context.Database.EnsureCreatedAsync();

            // 运行基准测试
            await benchmarkService.RunAllBenchmarksAsync();

            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[green]测试完成[/]").LeftJustified());
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "程序执行出错");
            AnsiConsole.Write(new Rule("[red]错误[/]").LeftJustified());
            AnsiConsole.MarkupLine($"[red]错误信息:[/] {Markup.Escape(ex.Message)}");
        }

        // 显示优化建议
        ShowOptimizationTips();
    }

    private static void ShowHeader()
    {
        var header = new FigletText("PostgreSQL")
            .Centered()
            .Color(Color.Cyan1);

        var subtitle = new Markup("[bold yellow]批量更新性能测试 (Dapper + .NET 10)[/]")
            .Centered();

        AnsiConsole.Write(header);
        AnsiConsole.Write(subtitle);
        AnsiConsole.WriteLine();
    }

    private static void ShowOptimizationTips()
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[cyan]优化建议[/]").LeftJustified());
        AnsiConsole.WriteLine();

        var tips = new[]
        {
            ("UNNEST", "green", "始终使用 UNNEST 进行批量更新 - 性能最佳，单次往返"),
            ("分批处理", "blue", "每批 5000-10000 条，注意 65k 参数限制"),
            ("条件更新", "yellow", "使用单个 UPDATE 语句配合索引字段"),
            ("事务管理", "magenta", "批量更新使用事务，确保数据一致性"),
            ("监控查询", "cyan", "定期检查慢查询和索引使用情况"),
            ("维护统计", "grey", "定期 ANALYZE 更新统计信息"),
            ("连接池", "aqua", "使用连接池，避免频繁打开关闭连接"),
            ("索引策略", "violet", "为 WHERE 条件创建合适的索引"),
            ("批量大小", "orchid", "根据实际数据量调整批次大小"),
            ("参数化", "lime", "始终使用参数化查询，防止 SQL 注入")
        };

        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.Grey)
            .AddColumn("[bold]主题[/]")
            .AddColumn("[bold]建议[/]");

        foreach (var (topic, color, tip) in tips)
        {
            table.AddRow(
                $"[{color}]{topic}[/]",
                tip
            );
        }

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();

        var highlightPanel = new Panel($"""
            [bold yellow on blue] 性能提示: [/]

            循环更新 → UNNEST 可提升 [bold green]50-100 倍[/] 性能

            UNNEST 分批处理可达 [bold cyan]90,000+ 条/秒[/]
            """)
        {
            Border = BoxBorder.Double,
            BorderStyle = Style.Parse("green"),
            Padding = new Padding(2, 1)
        };

        AnsiConsole.Write(highlightPanel);
    }
}
