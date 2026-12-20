using UnityEngine.Scripting;

// Managed Stripping では、asmdef の参照だけでは未使用アセンブリは残らない。
// AudioPolicy を呼ばない作品でも WindowsQuitWorkaround の RuntimeInitializeOnLoadMethod を保持する。
[assembly: AlwaysLinkAssembly]
