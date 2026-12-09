#if VCONTAINER_ENABLED
using System;
using VContainer;

namespace Saven.Samples.VContainerTest
{
    static class VContainerTestFileDiagnostics
    {
        const string _fileName = "vcontainer-test.dat";
        const string _encryptedFileName = "vcontainer-test-encrypted.dat";

        // The sample's manual reload and corruption checks access the files directly.
        internal static string Register(IContainerBuilder builder)
        {
            var settings = SavenSettings.LoadFromResources();
            if (settings == null)
                throw new InvalidOperationException("Create the settings asset in Window > Saven > Settings.");

            var fileName = settings.EncryptLocalSaves ? _encryptedFileName : _fileName;
            SavenManager.SaveOnPause = false;

            builder.RegisterInstance(settings.CreateSaveStore(fileName));
            return fileName;
        }
    }
}
#endif
