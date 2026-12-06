using SgaPods.Core.Models;

namespace SgaPods.Core.Abstractions;

public interface ISettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}
