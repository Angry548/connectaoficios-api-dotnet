BEGIN TRANSACTION;
GO

CREATE TABLE [RefreshTokens] (
    [Id] int NOT NULL IDENTITY,
    [UsuarioId] int NOT NULL,
    [TokenHash] varchar(64) NOT NULL,
    [FechaCreacion] datetime2 NOT NULL,
    [FechaExpiracion] datetime2 NOT NULL,
    [FechaRevocacion] datetime2 NULL,
    [ReemplazadoPorTokenHash] varchar(64) NULL,
    CONSTRAINT [PK_RefreshTokens] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_RefreshTokens_Usuarios_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [Usuarios] ([Id]) ON DELETE CASCADE
);
GO

CREATE INDEX [IX_RefreshTokens_FechaExpiracion] ON [RefreshTokens] ([FechaExpiracion]);
GO

CREATE UNIQUE INDEX [IX_RefreshTokens_TokenHash] ON [RefreshTokens] ([TokenHash]);
GO

CREATE INDEX [IX_RefreshTokens_UsuarioId] ON [RefreshTokens] ([UsuarioId]);
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261130042052_AddRefreshTokens', N'8.0.31');
GO

COMMIT;
GO

