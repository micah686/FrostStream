namespace AppHost;

public static class ContainerImages
{
    // Keep in sync with Infrastructure/PostgresServer/Dockerfile.
    public const string Postgres = "docker.io/library/postgres";
    public const string PostgresTag = "18.3";
    public const string OpenBao = "openbao/openbao";
    public const string OpenBaoTag = "2.5.5";
    public const string OpenFga = "openfga/openfga";
    public const string OpenFgaTag = "v1.18.0";
    public const string Python = "docker.io/library/python";
    public const string PythonTag = "3.13-alpine";
    public const string PythonDigest = "b47659d21a60135f52f162f9a9234784dcef99bdbaf6cd57c8486bfd0eddb29d";
}
