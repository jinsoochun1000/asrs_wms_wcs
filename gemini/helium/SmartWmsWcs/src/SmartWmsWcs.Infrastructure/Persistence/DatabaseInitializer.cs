using Microsoft.EntityFrameworkCore;
using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;

namespace SmartWmsWcs.Infrastructure.Persistence;

public class DatabaseInitializer
{
    private readonly IDbContextFactory<WmsDbContext> _factory;
    private readonly WarehouseConfig _config;

    public DatabaseInitializer(IDbContextFactory<WmsDbContext> factory, WarehouseConfig config)
    {
        _factory = factory;
        _config = config;
    }

    public async Task InitializeAndSeedAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        // WAL 모드 활성화 및 동시성 옵션 설정
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        await db.Database.ExecuteSqlRawAsync("PRAGMA synchronous=NORMAL;");
        await db.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=5000;");

        bool seeded = false;

        if (!await db.Items.AnyAsync())
        {
            db.Items.AddRange(BuildDefaultItems());
            await db.SaveChangesAsync();
            seeded = true;
        }

        if (!await db.Locations.AnyAsync())
        {
            var locations = BuildDefaultLocations(_config);
            db.Locations.AddRange(locations);
            await db.SaveChangesAsync();
            seeded = true;
        }

        if (!await db.CraneStatuses.AnyAsync())
        {
            var cranes = Enumerable.Range(1, _config.AisleCount)
                .Select(aisle => new CraneStatus
                {
                    CraneId = $"SC-{aisle:00}",
                    Aisle = aisle,
                    State = CraneState.Idle,
                    CurrentBay = _config.InboundPortBay,
                    CurrentLevel = _config.InboundPortLevel,
                    TargetBay = _config.InboundPortBay,
                    TargetLevel = _config.InboundPortLevel,
                    SpeedX = _config.CraneSpeedX,
                    SpeedY = _config.CraneSpeedY,
                    UpdatedAt = DateTime.Now
                }).ToList();

            db.CraneStatuses.AddRange(cranes);
            await db.SaveChangesAsync();
            seeded = true;
        }

        // 초기 테스트 재고(약 40% 적재) 시드 주입
        if (seeded && !await db.Inventories.AnyAsync())
        {
            var items = await db.Items.ToListAsync();
            var locations = await db.Locations.ToListAsync();
            var rng = new Random(20261231);

            int targetOccupied = (int)Math.Round(locations.Count * _config.SeedOccupancyRate);
            // 몇 개 셀은 점검/차단(Blocked)으로 설정해 시각화 데모 강화
            var blockedCells = locations
                .Where(l => (l.Aisle == 1 && l.Side == LocationSide.R && l.Bay == 19 && l.Level == 9) ||
                            (l.Aisle == 2 && l.Side == LocationSide.L && l.Bay == 15 && l.Level == 8) ||
                            (l.Aisle == 3 && l.Side == LocationSide.R && l.Bay == 18 && l.Level == 10))
                .ToList();
            foreach (var b in blockedCells)
            {
                b.Status = LocationStatus.Blocked;
                b.Note = "정기 점검중";
            }

            var selectable = locations.Where(l => l.Status == LocationStatus.Empty).ToList();
            // ABC 특성이 어느 정도 보이도록 가중 배치
            var shuffled = selectable.OrderBy(_ => rng.Next()).Take(targetOccupied).ToList();
            var newInventories = new List<Inventory>(shuffled.Count);

            foreach (var loc in shuffled)
            {
                ItemMaster sku;
                if (loc.Bay <= 7 && loc.Level <= 4 && rng.NextDouble() < 0.70)
                {
                    var aItems = items.Where(i => i.AbcClass == AbcClass.A).ToList();
                    sku = aItems[rng.Next(aItems.Count)];
                }
                else if (loc.Bay >= 14 && loc.Level >= 7 && rng.NextDouble() < 0.70)
                {
                    var cItems = items.Where(i => i.AbcClass == AbcClass.C).ToList();
                    sku = cItems[rng.Next(cItems.Count)];
                }
                else
                {
                    sku = items[rng.Next(items.Count)];
                }

                int daysAgo = rng.Next(1, 90);
                int shelfLifeDays = sku.AbcClass == AbcClass.A ? rng.Next(15, 180)
                    : sku.AbcClass == AbcClass.B ? rng.Next(60, 270)
                    : rng.Next(120, 480);

                var inboundDate = DateTime.Now.AddDays(-daysAgo);
                newInventories.Add(new Inventory
                {
                    LocationId = loc.LocationId,
                    SkuCode = sku.SkuCode,
                    Quantity = rng.Next(10, 120),
                    LotNo = $"LOT-{inboundDate:yyMMdd}-{rng.Next(100, 999)}",
                    InboundDate = inboundDate,
                    ExpiryDate = inboundDate.AddDays(shelfLifeDays),
                    WeightKg = Math.Round(100 + rng.NextDouble() * (sku.MaxLoadWeightKg - 150), 1),
                    UpdatedAt = DateTime.Now
                });
                loc.Status = LocationStatus.Occupied;
                loc.UpdatedAt = DateTime.Now;
            }

            db.Inventories.AddRange(newInventories);
            db.EventLogs.Add(new EventLog
            {
                Timestamp = DateTime.Now,
                Level = EventLogLevel.Info,
                Source = "DB_INIT",
                Message = $"SQLite WAL 초기화 완료 — 마스터 {items.Count}건, 로케이션 {locations.Count}셀, 초기재고 {newInventories.Count}건({_config.SeedOccupancyRate:P0})"
            });
            await db.SaveChangesAsync();
        }
    }

    private static List<ItemMaster> BuildDefaultItems() =>
    [
        new() { SkuCode = "SKU-A001", ItemName = "자동차 배터리 모듈 12V", Category = "전장부품", AbcClass = AbcClass.A, SafetyStock = 300, MaxLoadWeightKg = 950 },
        new() { SkuCode = "SKU-A002", ItemName = "서보 모터 드라이버 2kW", Category = "제어기기", AbcClass = AbcClass.A, SafetyStock = 250, MaxLoadWeightKg = 600 },
        new() { SkuCode = "SKU-A003", ItemName = "반도체 웨이퍼 캐리어", Category = "반도체", AbcClass = AbcClass.A, SafetyStock = 400, MaxLoadWeightKg = 450 },
        new() { SkuCode = "SKU-A004", ItemName = "PLC 메인 CPU 유닛", Category = "제어기기", AbcClass = AbcClass.A, SafetyStock = 200, MaxLoadWeightKg = 350 },
        new() { SkuCode = "SKU-B001", ItemName = "인버터 컨트롤 보드", Category = "전장부품", AbcClass = AbcClass.B, SafetyStock = 180, MaxLoadWeightKg = 550 },
        new() { SkuCode = "SKU-B002", ItemName = "리니어 가이드 레일 2m", Category = "기구부품", AbcClass = AbcClass.B, SafetyStock = 150, MaxLoadWeightKg = 1100 },
        new() { SkuCode = "SKU-B003", ItemName = "산업용 포토 센서 패키지", Category = "센서류", AbcClass = AbcClass.B, SafetyStock = 220, MaxLoadWeightKg = 300 },
        new() { SkuCode = "SKU-B004", ItemName = "감속기 기어 박스 R80", Category = "기구부품", AbcClass = AbcClass.B, SafetyStock = 120, MaxLoadWeightKg = 1200 },
        new() { SkuCode = "SKU-C001", ItemName = "예비용 컨베이어 롤러", Category = "유지보수", AbcClass = AbcClass.C, SafetyStock = 80, MaxLoadWeightKg = 800 },
        new() { SkuCode = "SKU-C002", ItemName = "케이블 체인 어셈블리", Category = "소모품", AbcClass = AbcClass.C, SafetyStock = 60, MaxLoadWeightKg = 500 },
        new() { SkuCode = "SKU-C003", ItemName = "특수 윤활 그리스 20L", Category = "소모품", AbcClass = AbcClass.C, SafetyStock = 50, MaxLoadWeightKg = 700 },
        new() { SkuCode = "SKU-C004", ItemName = "제어반 쿨링 팬 220V", Category = "유지보수", AbcClass = AbcClass.C, SafetyStock = 70, MaxLoadWeightKg = 400 }
    ];

    private static List<Location> BuildDefaultLocations(WarehouseConfig config)
    {
        var result = new List<Location>(config.TotalCells);
        foreach (int aisle in Enumerable.Range(1, config.AisleCount))
        {
            foreach (var side in new[] { LocationSide.L, LocationSide.R })
            {
                foreach (int level in Enumerable.Range(1, config.LevelCount))
                {
                    foreach (int bay in Enumerable.Range(1, config.BayCount))
                    {
                        foreach (int depth in Enumerable.Range(1, config.DepthCount))
                        {
                            result.Add(new Location
                            {
                                LocationId = Location.BuildLocationId(aisle, side, bay, level, depth),
                                Aisle = aisle,
                                Side = side,
                                Bay = bay,
                                Level = level,
                                Depth = depth,
                                Status = LocationStatus.Empty,
                                MaxWeightKg = level <= 3 ? 1500.0 : (level <= 7 ? 1200.0 : 900.0),
                                UpdatedAt = DateTime.Now
                            });
                        }
                    }
                }
            }
        }
        return result;
    }
}
