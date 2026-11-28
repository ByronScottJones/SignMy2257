using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace SignMy2257.Infrastructure.Security;

/// <summary>Encrypts the ASP.NET Core data protection key ring with the master key.</summary>
public sealed class MasterKeyXmlEncryptor(EnvelopeCipher cipher) : IXmlEncryptor
{
    internal const string Context = "data-protection-key";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var value = cipher.Protect(plaintextElement.ToString(SaveOptions.DisableFormatting), Context);
        return new EncryptedXmlInfo(new XElement("signMyEncryptedKey", value), typeof(MasterKeyXmlDecryptor));
    }
}

/// <summary>Created by data protection through its type name stored beside each key.</summary>
public sealed class MasterKeyXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement) => XElement.Parse(
        services.GetRequiredService<EnvelopeCipher>().Unprotect(encryptedElement.Value, MasterKeyXmlEncryptor.Context));
}
