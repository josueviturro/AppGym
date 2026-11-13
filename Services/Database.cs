using Microsoft.Data.Sqlite;
using System;
using System.Globalization;
using System.IO;

namespace AppGym
{
    // Base de datos local (SQLite) en Documentos\LyonFit\Datos\appgym.db (ver Rutas).
    //
    // Todas las tablas llevan tres columnas pensadas para la sincronización con la nube:
    //   updated_at      fecha/hora UTC de la última modificación
    //   deleted         borrado lógico (1 = borrado); las filas no se eliminan de verdad
    //   sync_pendiente  1 si el cambio todavía no se subió a la nube
    // Los ids son GUID generados en la PC, así que no chocan entre equipos.
    public static class Database
    {
        private const int VersionEsquema = 2;

        public static string Carpeta => Rutas.Datos;

        public static string RutaArchivo => Path.Combine(Carpeta, "appgym.db");

        private static string ConnectionString => new SqliteConnectionStringBuilder
        {
            DataSource = RutaArchivo,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString();

        public static SqliteConnection Abrir()
        {
            var conexion = new SqliteConnection(ConnectionString);
            conexion.Open();
            return conexion;
        }

        public static void Inicializar()
        {
            Directory.CreateDirectory(Carpeta);
            Directory.CreateDirectory(Rutas.CopiasDeSeguridad);
            MigrarDesdeUbicacionAnterior();

            using var conexion = Abrir();
            Ejecutar(conexion, "PRAGMA journal_mode = WAL;");

            var version = Convert.ToInt32(Escalar(conexion, "PRAGMA user_version;"));
            if (version < 1)
            {
                Ejecutar(conexion, EsquemaV1);
            }
            if (version < 2)
            {
                // v2: el ingreso es con DNI por teclado, ya no con tags. En los accesos se
                // guarda el DNI tipeado. La columna socios.tag queda sin uso.
                Ejecutar(conexion, "ALTER TABLE accesos RENAME COLUMN tag TO dni_ingresado;");
            }

            if (version < VersionEsquema)
            {
                Ejecutar(conexion, $"PRAGMA user_version = {VersionEsquema};");
            }

            Logger.Info($"[Datos] Base de datos lista en {RutaArchivo}");
        }

        // Las versiones anteriores guardaban todo en %LOCALAPPDATA%\AppGym (oculta).
        // Si la carpeta nueva todavía no tiene base y la vieja sí, se mueven los
        // archivos (base, sus temporales y config.json). Solo pasa una vez.
        private static void MigrarDesdeUbicacionAnterior()
        {
            var baseAnterior = Path.Combine(Rutas.DatosAnteriores, "appgym.db");
            if (File.Exists(RutaArchivo) || !File.Exists(baseAnterior)) return;

            var nombres = new[] { "appgym.db", "appgym.db-wal", "appgym.db-shm", "config.json" };
            var copiados = new System.Collections.Generic.List<string>();
            try
            {
                // Primero se copia todo; los originales se borran solo si todo salió bien.
                foreach (var nombre in nombres)
                {
                    var origen = Path.Combine(Rutas.DatosAnteriores, nombre);
                    if (!File.Exists(origen)) continue;
                    var destino = Path.Combine(Carpeta, nombre);
                    File.Copy(origen, destino, overwrite: true);
                    copiados.Add(destino);
                }
            }
            catch (Exception ex)
            {
                // No se pudo copiar (por ejemplo, otra copia de la app abierta): se
                // deshace lo copiado y los datos siguen intactos en la ubicación vieja.
                foreach (var archivo in copiados)
                {
                    try { File.Delete(archivo); } catch { }
                }
                Logger.Error($"[Datos] No se pudieron mover los datos desde {Rutas.DatosAnteriores}", ex);
                throw new InvalidOperationException(
                    $"No se pudieron mover los datos a {Carpeta}. Cerrá cualquier otra copia de la app y volvé a abrirla.", ex);
            }

            foreach (var nombre in nombres)
            {
                try { File.Delete(Path.Combine(Rutas.DatosAnteriores, nombre)); }
                catch (Exception ex) { Logger.Aviso($"[Datos] No se pudo borrar {nombre} de la ubicación anterior: {ex.Message}"); }
            }
            Logger.Info($"[Datos] Datos movidos de {Rutas.DatosAnteriores} a {Carpeta}");
        }

        // Copia de seguridad en "Copias de seguridad", con fecha y hora en el nombre.
        // Devuelve la ruta del archivo creado.
        public static string CopiaDeSeguridad()
        {
            Directory.CreateDirectory(Rutas.CopiasDeSeguridad);
            var destino = Path.Combine(Rutas.CopiasDeSeguridad, $"appgym-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.db");
            CopiaDeSeguridad(destino);
            return destino;
        }

        // Copia de seguridad consistente aunque la app esté usando la base.
        public static void CopiaDeSeguridad(string destino)
        {
            if (File.Exists(destino)) File.Delete(destino);

            using var origen = Abrir();
            using var copia = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destino, Pooling = false }.ToString());
            copia.Open();
            origen.BackupDatabase(copia);
        }

        // Cantidad de registros modificados que todavía no se subieron a la nube.
        public static long ContarPendientesSync()
        {
            using var conexion = Abrir();
            return Convert.ToInt64(Escalar(conexion, @"
SELECT (SELECT COUNT(*) FROM socios    WHERE sync_pendiente = 1)
     + (SELECT COUNT(*) FROM pagos     WHERE sync_pendiente = 1)
     + (SELECT COUNT(*) FROM planes    WHERE sync_pendiente = 1)
     + (SELECT COUNT(*) FROM productos WHERE sync_pendiente = 1)
     + (SELECT COUNT(*) FROM accesos   WHERE sync_pendiente = 1);"));
        }

        // ----- Ayudas para los servicios -----

        public static string NuevoId() => Guid.NewGuid().ToString("N");

        public static string AhoraUtc() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

        public static string? Fecha(DateTime? valor) => valor?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static string FechaHora(DateTime valor) => valor.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        public static string Monto(decimal valor) => valor.ToString(CultureInfo.InvariantCulture);

        public static object Valor(object? valor) => valor ?? DBNull.Value;

        public static string? LeerTexto(SqliteDataReader r, string columna)
        {
            var i = r.GetOrdinal(columna);
            return r.IsDBNull(i) ? null : r.GetString(i);
        }

        public static DateTime? LeerFecha(SqliteDataReader r, string columna)
        {
            var texto = LeerTexto(r, columna);
            if (string.IsNullOrEmpty(texto)) return null;
            return DateTime.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha) ? fecha : null;
        }

        public static decimal LeerMonto(SqliteDataReader r, string columna)
        {
            var texto = LeerTexto(r, columna);
            return decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var monto) ? monto : 0m;
        }

        public static bool LeerBool(SqliteDataReader r, string columna)
        {
            var i = r.GetOrdinal(columna);
            return !r.IsDBNull(i) && r.GetInt64(i) != 0;
        }

        public static SqliteCommand Comando(SqliteConnection conexion, string sql, params (string Nombre, object? Valor)[] parametros)
        {
            var cmd = conexion.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (nombre, valor) in parametros)
            {
                cmd.Parameters.AddWithValue(nombre, Valor(valor));
            }
            return cmd;
        }

        private static void Ejecutar(SqliteConnection conexion, string sql)
        {
            using var cmd = conexion.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static object? Escalar(SqliteConnection conexion, string sql)
        {
            using var cmd = conexion.CreateCommand();
            cmd.CommandText = sql;
            return cmd.ExecuteScalar();
        }

        private const string EsquemaV1 = @"
CREATE TABLE IF NOT EXISTS socios (
    id                            TEXT PRIMARY KEY,
    dni                           TEXT NOT NULL,
    nombres                       TEXT NOT NULL DEFAULT '',
    apellido                      TEXT NOT NULL DEFAULT '',
    fecha_nacimiento              TEXT,
    telefono                      TEXT,
    contacto_emergencia_nombre    TEXT,
    contacto_emergencia_telefono  TEXT,
    tag                           TEXT,
    actividad                     TEXT,
    fecha_vencimiento             TEXT,
    arancel                       TEXT,
    fecha_alta                    TEXT,
    updated_at                    TEXT NOT NULL,
    deleted                       INTEGER NOT NULL DEFAULT 0,
    sync_pendiente                INTEGER NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_socios_dni ON socios(dni) WHERE deleted = 0;
CREATE INDEX IF NOT EXISTS ix_socios_tag ON socios(tag) WHERE deleted = 0;

CREATE TABLE IF NOT EXISTS pagos (
    id                       TEXT PRIMARY KEY,
    socio_dni                TEXT NOT NULL,
    socio_nombre             TEXT NOT NULL DEFAULT '',
    arancel                  TEXT NOT NULL DEFAULT '',
    monto                    TEXT NOT NULL,
    fecha_pago               TEXT NOT NULL,
    fecha_vencimiento_nueva  TEXT,
    transferencia            INTEGER NOT NULL DEFAULT 0,
    updated_at               TEXT NOT NULL,
    deleted                  INTEGER NOT NULL DEFAULT 0,
    sync_pendiente           INTEGER NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS ix_pagos_fecha ON pagos(fecha_pago);
CREATE INDEX IF NOT EXISTS ix_pagos_dni ON pagos(socio_dni);

CREATE TABLE IF NOT EXISTS planes (
    id              TEXT PRIMARY KEY,
    nombre          TEXT NOT NULL,
    precio          TEXT NOT NULL,
    updated_at      TEXT NOT NULL,
    deleted         INTEGER NOT NULL DEFAULT 0,
    sync_pendiente  INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS productos (
    id              TEXT PRIMARY KEY,
    nombre          TEXT NOT NULL,
    precio          TEXT NOT NULL,
    updated_at      TEXT NOT NULL,
    deleted         INTEGER NOT NULL DEFAULT 0,
    sync_pendiente  INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS accesos (
    id              TEXT PRIMARY KEY,
    socio_dni       TEXT,
    socio_nombre    TEXT,
    tag             TEXT NOT NULL,
    fecha           TEXT NOT NULL,
    concedido       INTEGER NOT NULL,
    motivo          TEXT NOT NULL DEFAULT '',
    updated_at      TEXT NOT NULL,
    deleted         INTEGER NOT NULL DEFAULT 0,
    sync_pendiente  INTEGER NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS ix_accesos_fecha ON accesos(fecha);
CREATE INDEX IF NOT EXISTS ix_accesos_dni ON accesos(socio_dni);
";
    }
}
