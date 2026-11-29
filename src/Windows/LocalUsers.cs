using System.Runtime.InteropServices;
namespace AccountManager.Windows;

public static class LocalUsers
{
    [StructLayout(LayoutKind.Sequential)]
    private struct UserInfo { public IntPtr Name, FullName, Comment; public uint Flags, RelativeId; }
    [DllImport("netapi32.dll",CharSet=CharSet.Unicode)]
    private static extern int NetUserEnum(string? server,int level,int filter,out IntPtr buffer,int preferred,out int read,out int total,ref uint resume);
    [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(IntPtr buffer);
    public static IReadOnlyList<string> Available(string current)
    {
        var names=new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase){current};
        uint resume=0;int code;
        do{
            code=NetUserEnum(null,20,2,out var buffer,-1,out int count,out _,ref resume);
            try{
                if(code is not (0 or 234))break;
                for(int i=0;i<count;i++){
                    var user=Marshal.PtrToStructure<UserInfo>(buffer+i*Marshal.SizeOf<UserInfo>());
                    if((user.Flags&2)==0 && Marshal.PtrToStringUni(user.Name) is string name)
                        names.Add(Environment.MachineName+"\\"+name);
                }
            }finally{if(buffer!=IntPtr.Zero)NetApiBufferFree(buffer);}
        }while(code==234);
        return names.ToList();
    }
}
