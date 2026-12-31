namespace AsrsDemo.Contracts.Cranes;

/// <summary>크레인과 통신이 끊겨 명령을 전달하지 못했다. 크레인은 명령을 받지 않은 상태다.</summary>
public sealed class CraneUnreachableException(int craneNo) : Exception($"{craneNo}호기와 통신이 끊겨 명령을 보낼 수 없습니다.");
