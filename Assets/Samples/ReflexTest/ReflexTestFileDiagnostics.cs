#if REFLEX_ENABLED
using System;
using Reflex.Core;

namespace Saven.Samples.ReflexTest
{
    static class ReflexTestFileDiagnostics
    {
        const string _fileName = "reflex-test.dat";
        const string _encryptedFileName = "reflex-test-encrypted.dat";

        // The sample's manual reload and corruption checks access the files directly.
        internal static string Register(ContainerBuilder builder)
        {
            var settings = SavenSettings.LoadFromResources();
            if (settings == null)
                throw new InvalidOperationException("Create the settings asset in Window > Saven > Settings.");

            var fileName = settings.EncryptLocalSaves ? _encryptedFileName : _fileName;
            SavenManager.SaveOnPause = false;

            builder.RegisterValue(settings.CreateSaveStore(fileName));
            return fileName;
        }
    }
}
#endif
