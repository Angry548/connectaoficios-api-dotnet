-- Ejecutar en la base autorizada de ConnectaOficios después de hacer un respaldo.
-- Equivalente a la migración EF 20260917012828_AddPasswordResetFields.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.Usuarios', N'U') IS NULL
       OR OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        THROW 50001, N'Falta el esquema inicial de ConnectaOficios.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
                   WHERE MigrationId = N'20260916151532_InitialIdentitySchema')
        THROW 50002, N'Verifique el esquema base y su historial EF antes de continuar.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
                   WHERE MigrationId = N'20260917012828_AddPasswordResetFields')
    BEGIN
        IF COL_LENGTH(N'dbo.Usuarios', N'PasswordResetTokenExpiresAt') IS NOT NULL
           OR COL_LENGTH(N'dbo.Usuarios', N'PasswordResetTokenHash') IS NOT NULL
            THROW 50003, N'Hay columnas existentes sin registro EF. Revisar la migración parcial.', 1;

        ALTER TABLE dbo.Usuarios ADD
            PasswordResetTokenExpiresAt datetime2 NULL,
            PasswordResetTokenHash nvarchar(64) NULL;

        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
        VALUES (N'20260917012828_AddPasswordResetFields', N'8.0.31');
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Usuarios')
                   AND name = N'PasswordResetTokenExpiresAt' AND TYPE_NAME(user_type_id) = N'datetime2'
                   AND scale = 7 AND is_nullable = 1)
       OR NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Usuarios')
                      AND name = N'PasswordResetTokenHash' AND TYPE_NAME(user_type_id) = N'nvarchar'
                      AND max_length = 128 AND is_nullable = 1)
        THROW 50004, N'El esquema de recuperación no corresponde a la migración EF.', 1;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
