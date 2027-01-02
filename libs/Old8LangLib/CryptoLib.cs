using System.Security.Cryptography;
using System.Text;

namespace Old8LangLib;

public static class CryptoLib
{
    public static string AesDecrypt(string cipherText, string key, string iv)
    {
        byte[] cipherBytes = Convert.FromBase64String(cipherText);
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        byte[] ivBytes = Encoding.UTF8.GetBytes(iv);

        using Aes aes = Aes.Create();
        aes.Key = keyBytes;
        aes.IV = ivBytes;

        ICryptoTransform decryptor = aes.CreateDecryptor();
        using MemoryStream ms = new();
        using CryptoStream cs = new(ms, decryptor, CryptoStreamMode.Write);

        cs.Write(cipherBytes, 0, cipherBytes.Length);
        cs.FlushFinalBlock();
        return Encoding.UTF8.GetString(ms.ToArray());
    }
    
    public static string AesEncrypt(string plainText, string key, string iv)
    {
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        byte[] ivBytes = Encoding.UTF8.GetBytes(iv);
        using Aes aes = Aes.Create();
        aes.Key = keyBytes;
        aes.IV = ivBytes;
        ICryptoTransform encryptor = aes.CreateEncryptor();
        using MemoryStream ms = new();
        using CryptoStream cs = new(ms, encryptor, CryptoStreamMode.Write);
        cs.Write(plainBytes, 0, plainBytes.Length);
        cs.FlushFinalBlock();
        return Convert.ToBase64String(ms.ToArray());
    }
    
    public static string RsaDecrypt(string cipherText, string privateKey)
    {
        byte[] cipherBytes = Convert.FromBase64String(cipherText);
        using RSA rsa = RSA.Create();
        rsa.FromXmlString(privateKey);
        return Encoding.UTF8.GetString(rsa.Decrypt(cipherBytes, RSAEncryptionPadding.OaepSHA256));
    }
    
    public static string RsaEncrypt(string plainText, string publicKey)
    {
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        using RSA rsa = RSA.Create();
        rsa.FromXmlString(publicKey);
        return Convert.ToBase64String(rsa.Encrypt(plainBytes, RSAEncryptionPadding.OaepSHA256));
    }
    
    public static string Sha256Hash(string input)
    {
        using SHA256 sha256 = SHA256.Create();
        byte[] hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(input));
        return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
    }
    
    public static string Sha512Hash(string input)
    {
        using SHA512 sha512 = SHA512.Create();
        byte[] hashBytes = sha512.ComputeHash(Encoding.UTF8.GetBytes(input));
        return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
    }
    
    public static string HmacSha256Hash(string input, string key)
    {
        using HMACSHA256 hmac = new(Encoding.UTF8.GetBytes(key));
        byte[] hashBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
        return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
    }
    
    public static string HmacSha512Hash(string input, string key)
    {
        using HMACSHA512 hmac = new(Encoding.UTF8.GetBytes(key));
        byte[] hashBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
        return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
    }
    
    public static string Base64Encode(string input)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(input));
    }
    
    public static string Base64Decode(string input)
    {
        return Encoding.UTF8.GetString(Convert.FromBase64String(input));
    }
    
    public static string XorEncrypt(string input, string key)
    {
        byte[] inputBytes = Encoding.UTF8.GetBytes(input);
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        byte[] outputBytes = new byte[inputBytes.Length];
        for (int i = 0; i < inputBytes.Length; i++)
        {
            outputBytes[i] = (byte)(inputBytes[i] ^ keyBytes[i % keyBytes.Length]);
        }
        return Convert.ToBase64String(outputBytes);
    }
    
    public static string XorDecrypt(string input, string key)
    {
        byte[] inputBytes = Convert.FromBase64String(input);
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        byte[] outputBytes = new byte[inputBytes.Length];
        for (int i = 0; i < inputBytes.Length; i++)
        {
            outputBytes[i] = (byte)(inputBytes[i] ^ keyBytes[i % keyBytes.Length]);
        }
        return Encoding.UTF8.GetString(outputBytes);
    }
    /// <summary>对原始字节求 SHA-256 摘要，返回 32 字节结果</summary>
    public static byte[] Sha256Bytes(byte[] input)
    {
        using SHA256 sha256 = SHA256.Create();
        return sha256.ComputeHash(input);
    }

    /// <summary>对原始字节求 SHA-512 摘要，返回 64 字节结果</summary>
    public static byte[] Sha512Bytes(byte[] input)
    {
        using SHA512 sha512 = SHA512.Create();
        return sha512.ComputeHash(input);
    }

    /// <summary>对原始字节计算 HMAC-SHA256</summary>
    public static byte[] HmacSha256Bytes(byte[] input, byte[] key)
    {
        using HMACSHA256 hmac = new(key);
        return hmac.ComputeHash(input);
    }

    /// <summary>AES 加密原始字节，返回密文字节</summary>
    public static byte[] AesEncryptBytes(byte[] plainBytes, byte[] key, byte[] iv)
    {
        using Aes aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        using ICryptoTransform encryptor = aes.CreateEncryptor();
        using MemoryStream ms = new();
        using CryptoStream cs = new(ms, encryptor, CryptoStreamMode.Write);
        cs.Write(plainBytes, 0, plainBytes.Length);
        cs.FlushFinalBlock();
        return ms.ToArray();
    }

    /// <summary>AES 解密原始字节，返回明文字节</summary>
    public static byte[] AesDecryptBytes(byte[] cipherBytes, byte[] key, byte[] iv)
    {
        using Aes aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        using ICryptoTransform decryptor = aes.CreateDecryptor();
        using MemoryStream ms = new();
        using CryptoStream cs = new(ms, decryptor, CryptoStreamMode.Write);
        cs.Write(cipherBytes, 0, cipherBytes.Length);
        cs.FlushFinalBlock();
        return ms.ToArray();
    }

    /// <summary>对字节做 Base64 编码</summary>
    public static string Base64EncodeBytes(byte[] input) => Convert.ToBase64String(input);

    /// <summary>把 Base64 文本解码为字节</summary>
    public static byte[] Base64DecodeBytes(string input) => Convert.FromBase64String(input);

    /// <summary>用重复密钥对字节做 XOR 变换（加密与解密同一操作）</summary>
    public static byte[] XorBytes(byte[] input, byte[] key)
    {
        if (key.Length == 0)
        {
            throw new ArgumentException("XorBytes 的密钥不能为空", nameof(key));
        }

        var output = new byte[input.Length];
        for (var i = 0; i < input.Length; i++)
        {
            output[i] = (byte)(input[i] ^ key[i % key.Length]);
        }

        return output;
    }
}
