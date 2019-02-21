 
 #can't figure what the output directory switch is.... this no work: -p:OutputDirectory=.\Nuget, nothing in docs works

 dotnet pack .\MavLink.Net.Core\MavLink.Net.Core.csproj -c debug --include-source --include-symbols  -p:SymbolPackageFormat=snupkg --no-build 
 
 dotnet pack .\MavLink.Net.Extensions\MavLink.Net.Extensions.csproj  -c debug --include-source --include-symbols  -p:SymbolPackageFormat=snupkg --no-build 