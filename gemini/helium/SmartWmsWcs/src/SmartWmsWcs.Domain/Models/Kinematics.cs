using SmartWmsWcs.Domain.Entities;

namespace SmartWmsWcs.Domain.Models;

/// <summary>
/// 체비쇼프 거리(Chebyshev Distance) 기반 스태커 크레인 물리 이동 모델
/// 수평(X) 및 수직(Y) 동시 주행 가정: T = Max(|ΔX|/Vx, |ΔY|/Vy)
/// </summary>
public static class Kinematics
{
    public static double CalculateTravelTime(
        double fromBay, double fromLevel,
        double toBay, double toLevel,
        double bayPitchM, double levelPitchM,
        double speedX, double speedY)
    {
        double dx = Math.Abs(toBay - fromBay) * bayPitchM;
        double dy = Math.Abs(toLevel - fromLevel) * levelPitchM;
        double tx = speedX > 0 ? dx / speedX : 0;
        double ty = speedY > 0 ? dy / speedY : 0;
        return Math.Max(tx, ty);
    }

    public static double CalculateTravelTime(
        double fromBay, double fromLevel,
        double toBay, double toLevel,
        WarehouseConfig config)
        => CalculateTravelTime(
            fromBay, fromLevel, toBay, toLevel,
            config.BayPitchM, config.LevelPitchM,
            config.CraneSpeedX, config.CraneSpeedY);

    /// <summary>
    /// 이동 경로 거리(체비쇼프 구동 시 실제 궤적의 L∞ 또는 유클리드 근사 거리 — 여기서는 주행 거리 지표로 유클리드 및 최대축 중 명확한 물리 거리 사용)
    /// </summary>
    public static double CalculateEuclideanDistanceM(
        double fromBay, double fromLevel,
        double toBay, double toLevel,
        double bayPitchM, double levelPitchM)
    {
        double dx = (toBay - fromBay) * bayPitchM;
        double dy = (toLevel - fromLevel) * levelPitchM;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// dt초 동안 목표 좌표를 향해 수평/수직 동시 주행한 결과 좌표를 반환한다.
    /// </summary>
    public static (double NewBay, double NewLevel, double MovedDistanceM, bool Arrived) StepTowards(
        double currentBay, double currentLevel,
        double targetBay, double targetLevel,
        double bayPitchM, double levelPitchM,
        double speedX, double speedY,
        double dtSeconds)
    {
        double maxDb = (speedX / bayPitchM) * dtSeconds;
        double maxDl = (speedY / levelPitchM) * dtSeconds;

        double diffB = targetBay - currentBay;
        double diffL = targetLevel - currentLevel;

        double stepB = Math.Abs(diffB) <= maxDb ? diffB : Math.Sign(diffB) * maxDb;
        double stepL = Math.Abs(diffL) <= maxDl ? diffL : Math.Sign(diffL) * maxDl;

        double newBay = currentBay + stepB;
        double newLevel = currentLevel + stepL;

        bool arrived = Math.Abs(targetBay - newBay) < 1e-4 && Math.Abs(targetLevel - newLevel) < 1e-4;
        if (arrived)
        {
            newBay = targetBay;
            newLevel = targetLevel;
        }

        double moved = Math.Sqrt(Math.Pow((newBay - currentBay) * bayPitchM, 2) +
                                 Math.Pow((newLevel - currentLevel) * levelPitchM, 2));
        return (newBay, newLevel, moved, arrived);
    }
}
