namespace SmartWmsWcs.Domain.Entities;

public class WarehouseConfig
{
    public int AisleCount { get; set; } = 3;
    public int LevelCount { get; set; } = 10;
    public int BayCount { get; set; } = 20;
    public int DepthCount { get; set; } = 1; // Single-Deep 기본, Double-Deep 확장 가능

    // 물리 치수 (meter)
    public double BayPitchM { get; set; } = 1.6;
    public double LevelPitchM { get; set; } = 1.5;

    // 스태커 크레인 기본 속도 및 포크 동작 시간
    public double CraneSpeedX { get; set; } = 3.2; // m/s (수평)
    public double CraneSpeedY { get; set; } = 1.2; // m/s (수직)
    public double ForkPickSeconds { get; set; } = 2.5;
    public double ForkPlaceSeconds { get; set; } = 2.5;

    // I/O 포트 좌표 (Bay, Level) — 0번 열 하단(1층) 기준
    public double InboundPortBay { get; set; } = 0.0;
    public double InboundPortLevel { get; set; } = 1.0;
    public double OutboundPortBay { get; set; } = 0.0;
    public double OutboundPortLevel { get; set; } = 1.0;

    // Aging 정책 임계 시간 (초)
    public double AgingThresholdSeconds { get; set; } = 60.0;

    // 초기 시드 적재율
    public double SeedOccupancyRate { get; set; } = 0.40;

    public int TotalCellsPerAisle => 2 * LevelCount * BayCount * DepthCount;
    public int TotalCells => AisleCount * TotalCellsPerAisle;
}
