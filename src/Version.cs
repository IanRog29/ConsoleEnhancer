// Version.cs - la version de ConsoleEnhancer y quien la publica, en las propiedades de los tres exe (clic derecho > Propiedades >
// Detalles, el Administrador de tareas, Microsoft Defender / SmartScreen). Lo compilan build.bat (ConsoleEnhancer.exe y
// "ConsoleEnhancer Settings.exe") y build_motor.bat (engine\ConsoleEnhancerEngine.exe). Con estos atributos csc escribe el recurso de
// version de Windows (VERSIONINFO): CompanyName, FileVersion, ProductVersion y LegalCopyright; FileDescription, ProductName y Comments
// salen del AssemblyInfo de cada exe (AssemblyTitle / AssemblyProduct / AssemblyDescription) y OriginalFilename / InternalName, del
// nombre del exe. El manifiesto de cada exe: resources\app.manifest y resources\engine.manifest.
// 1.2.3 (22-11-2026, DEFENDER): hasta la 1.2.2 los exe iban sin version (0.0.0.0), sin editor y con el manifiesto de serie de csc.
//
// AL PUBLICAR: CeVersion.Texto = la etiqueta sin la v (git tag v2.1 -> "2.1") y CeVersion.Orden, mas alta que la de antes. Lo comprueba scripts\empaquetar.ps1 con -Version
// (el CI de GitHub lo pasa con la etiqueta): si no coincide, no se monta el zip.
using System.Reflection;

[assembly: AssemblyCompany("IanRog29")]
[assembly: AssemblyCopyright("Copyright (C) 2026 IanRog29 and ConsoleEnhancer contributors. License: GPL-3.0")]
[assembly: AssemblyVersion(CeVersion.Numero)]
[assembly: AssemblyFileVersion(CeVersion.Numero)]
[assembly: AssemblyInformationalVersion(CeVersion.Texto)]

static class CeVersion
{
    // La version de la app, la que se ve: la etiqueta de git sin la v, el titulo de la Release, "Acerca de" y Propiedades > Detalles
    public const string Texto = "2.3.1";
    // (05-12) La de ORDEN, que no se ve: la de settings\version.txt (AjustesPc.ElegirPc compara con ella) y el numero de Windows. Las de
    // desarrollo llegaron a la 2.1.6 y la "2.0" publicada era por dentro la 2.2.0: con "2.1", settings\version.txt de quien uso esas la
    // tomaria por MAS ANTIGUA y trabajaria en una copia de sus ajustes. Cada version publicada sube esta (2.1 = 2.2.1; la siguiente, 2.2.2 o mas)
    public const string Orden = "2.2.45";   // (2.3.1 = 2.2.45: 15 s para encender la consola, sonido tras un relevo, Alt+F4 del mando, salida segura con Steam; 2.3 = 2.2.44; 2.2 = 2.2.38; sin publicar: 2.2.44 vuelve apagar el PC + Esc abre el menu + Remote Play experimental, 2.2.39 Añadir VFG, 2.2.40 Remote Play, 2.2.41 sin apagar el PC, 2.2.42 Remote Play a 1080p, 2.2.43 Remote Play PS5 integrado)
    // La de Windows: cuatro numeros (Orden + ".0")
    public const string Numero = Orden + ".0";
}
