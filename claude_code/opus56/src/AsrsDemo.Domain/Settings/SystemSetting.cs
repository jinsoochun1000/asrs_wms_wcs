namespace AsrsDemo.Domain.Settings;

/// <summary>운영 설정. Key는 appsettings.json과 같은 구성 경로를 쓴다. 예: Warehouse:Aisles</summary>
public sealed class SystemSetting
{
    public SystemSetting(string key, string value, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        Value = value;
        Description = description;
    }

    public string Key { get; private set; }
    public string Value { get; set; }
    public string Description { get; private set; }
}
