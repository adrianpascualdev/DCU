namespace G1.Identity.ContractTests
{
    internal static class SelectorTestAssets
    {
        internal static string CreateContentRoot()
        {
            var contentRoot = Path.Combine(
                Path.GetTempPath(),
                "G1.Identity.ContractTests",
                Guid.NewGuid().ToString("N"));
            var target = Path.Combine(contentRoot, "wwwroot", "selector");
            var source = FindSourceDirectory();

            DirectoryCopy(source, target);
            return contentRoot;
        }

        internal static string GetJavaScriptAssetPath()
        {
            var assets = Path.Combine(FindSourceDirectory(), "assets");
            var asset = Directory.EnumerateFiles(assets, "*.js", SearchOption.AllDirectories).FirstOrDefault();
            if (asset is null)
            {
                throw new FileNotFoundException("No se encontró ningún recurso JavaScript del selector.", assets);
            }

            return Path.GetRelativePath(FindSourceDirectory(), asset).Replace(Path.DirectorySeparatorChar, '/');
        }

        private static string FindSourceDirectory()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null)
            {
                var source = Path.Combine(directory.FullName, "src", "G1.Identity.Mock", "wwwroot", "selector");
                var index = Path.Combine(source, "index.html");
                if (File.Exists(index))
                {
                    return source;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException(
                "No se encontró src/G1.Identity.Mock/wwwroot/selector/index.html para inicializar el host de pruebas.");
        }

        private static void DirectoryCopy(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.EnumerateFiles(source))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            }

            foreach (var directory in Directory.EnumerateDirectories(source))
            {
                DirectoryCopy(directory, Path.Combine(target, Path.GetFileName(directory)));
            }
        }
    }
}
