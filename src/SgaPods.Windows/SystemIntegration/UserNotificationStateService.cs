using System.Runtime.InteropServices;
using SgaPods.Core.Abstractions;

namespace SgaPods.Windows.SystemIntegration;

public sealed class UserNotificationStateService : IUserPresenceService
{
    private const int QunsBusy = 2;
    private const int QunsRunningD3dFullScreen = 3;
    private const int QunsPresentationMode = 4;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    public bool IsFullscreenOrBusy()
    {
        try
        {
            if (SHQueryUserNotificationState(out int state) != 0)
            {
                return false;
            }

            return state is QunsBusy or QunsRunningD3dFullScreen or QunsPresentationMode;
        }
        catch
        {
            return false;
        }
    }
}
