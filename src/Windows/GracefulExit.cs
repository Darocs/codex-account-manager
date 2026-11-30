using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace AccountManager.Windows;

internal static class GracefulExit
{
    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess{public int Id;public FILETIME Start;}
    [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)]private static extern int RmStartSession(out uint session,uint flags,StringBuilder key);
    [DllImport("rstrtmgr.dll")]private static extern int RmRegisterResources(uint session,uint files,IntPtr names,uint processes,[In] UniqueProcess[] apps,uint services,IntPtr servicesList);
    [DllImport("rstrtmgr.dll")]private static extern int RmShutdown(uint session,uint flags,IntPtr progress);
    [DllImport("rstrtmgr.dll")]private static extern int RmEndSession(uint session);

    // Restart Manager asks this exact process to save and quit. Never request forced shutdown.
    internal static bool Request(Process process)
    {
        if(RmStartSession(out uint session,0,new StringBuilder(33))!=0)return false;
        try{
            long started=process.StartTime.ToUniversalTime().ToFileTimeUtc();
            var app=new UniqueProcess{Id=process.Id,Start=new FILETIME{dwLowDateTime=(int)started,dwHighDateTime=(int)(started>>32)}};
            return RmRegisterResources(session,0,IntPtr.Zero,1,[app],0,IntPtr.Zero)==0 && RmShutdown(session,0,IntPtr.Zero)==0;
        }finally{RmEndSession(session);}
    }
}
