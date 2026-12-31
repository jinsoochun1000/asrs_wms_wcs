namespace AsrsDemo.App.Services;

public interface IApplicationRestarter
{
    /// <summary>프로그램을 정상 종료한 뒤 다시 시작한다.</summary>
    void Restart();
}
