using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Contracts.Stations;

/// <summary>
/// 작업자가 현장에서 손으로 옮긴 파렛트. 시뮬레이터는 가상 창고의 실물을 옮기고,
/// 실제 설비에서는 사람이 이미 옮긴 뒤이므로 센서로 확인만 한다.
/// </summary>
public interface IFieldHandling
{
    /// <summary>파렛트를 있던 곳(크레인, 입고대, 셀)에서 치우고 셀에 넣는다.</summary>
    /// <returns>넣을 수 없으면 사유, 옮겼으면 null.</returns>
    string? PlaceInCell(string lpn, double weightKg, int aisle, RackSide side, int bay, int level);

    /// <returns>출고대에 놓을 수 없으면 사유, 옮겼으면 null.</returns>
    string? PlaceAtOutbound(string lpn, double weightKg, int aisle);

    /// <summary>크레인에 실린 파렛트를 내려 창고 밖으로 치운다.</summary>
    void TakeOffCrane(string lpn, int aisle);
}
