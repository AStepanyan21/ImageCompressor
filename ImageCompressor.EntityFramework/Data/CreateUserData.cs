namespace ImageCompressor.EntityFramework.Data;

public class CreateUserData
{
    public string Username { set; get; } = string.Empty;
    public string HashedPassword { set; get; } = string.Empty;
}