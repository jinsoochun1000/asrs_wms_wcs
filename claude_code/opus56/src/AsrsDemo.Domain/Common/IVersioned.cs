namespace AsrsDemo.Domain.Common;

/// <summary>동시성 토큰을 가진 엔터티. 값은 저장할 때 DbContext가 증가시킨다.</summary>
public interface IVersioned
{
    int Version { get; }
}
