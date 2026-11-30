using System.Text.Json;

namespace AccountManager.Windows;

public sealed record CodexLogin(string Kind,string? Email)
{
    public bool SignedIn => Kind is "chatgpt" or "apiKey" or "amazonBedrock" or "gcp";
}

public sealed partial class CodexChatReader
{
    public async Task<CodexLogin> Login(CancellationToken token)
    {
        var result=await Request("account/read",new {refreshToken=false},token);
        var account=result.GetProperty("account");
        if(account.ValueKind==JsonValueKind.Null)return new("signedOut",null);
        string? email=StringValue(account,"email")?.Trim();
        return new(StringValue(account,"type")??"unknown",string.IsNullOrWhiteSpace(email) || email.Any(char.IsControl)?null:email);
    }
}
