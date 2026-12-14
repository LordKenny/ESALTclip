using System.Text.RegularExpressions;

namespace ClipForge.Highlights;

internal static class ValveReplayUrl
{
    // Valve's published replay URLs can be HTTP-only. Never upgrade them blindly.
    internal static bool Valid(Uri? u)=>u is not null&&u.IsAbsoluteUri&&
        (u.Scheme=="http"||u.Scheme=="https")&&u.IsDefaultPort&&u.UserInfo.Length==0&&
        Regex.IsMatch(u.IdnHost,@"\Areplay[0-9]+\.valve\.net\z",RegexOptions.CultureInvariant)&&
        Regex.IsMatch(u.AbsolutePath,@"\A/730/[a-zA-Z0-9_-]+\.dem\.bz2\z",RegexOptions.CultureInvariant)&&u.Query.Length==0&&u.Fragment.Length==0;
    internal static Uri Redirect(Uri current,Uri? location)
    {
        if(location is null||!Uri.TryCreate(current,location,out var next)||!Valid(next))
            throw new InvalidOperationException("Redirection Valve refusée : destination non autorisée.");
        if(current.Scheme=="https"&&next.Scheme=="http")
            throw new InvalidOperationException("Redirection HTTPS vers HTTP refusée.");
        return next;
    }
    internal static string CacheKey(Uri u)
    {
        if(!Valid(u))throw new ArgumentException("Lien Valve invalide.");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(u.IdnHost+u.AbsolutePath))).ToLowerInvariant();
    }
}
