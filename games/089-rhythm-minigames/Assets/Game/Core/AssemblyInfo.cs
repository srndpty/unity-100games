using System.Runtime.CompilerServices;

// Conductor を直接進める口は Performance だけが使う（採点とミスの配る順をそろえるため）。テストにだけ公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G089.Core.Tests")]
