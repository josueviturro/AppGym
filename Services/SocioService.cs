using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;

namespace AppGym
{
    public class SocioService
    {
        private const string Columnas =
            "id, dni, nombres, apellido, fecha_nacimiento, telefono, contacto_emergencia_nombre, " +
            "contacto_emergencia_telefono, actividad, fecha_vencimiento, arancel, fecha_alta";

        public List<Socio> GetAll()
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"SELECT {Columnas} FROM socios WHERE deleted = 0 ORDER BY apellido COLLATE NOCASE, nombres COLLATE NOCASE, dni");
            return Leer(cmd);
        }

        public Socio? GetByDni(string dni)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"SELECT {Columnas} FROM socios WHERE deleted = 0 AND dni = $dni LIMIT 1", ("$dni", dni));
            var lista = Leer(cmd);
            return lista.Count > 0 ? lista[0] : null;
        }

        public void Create(Socio socio)
        {
            using var conexion = Database.Abrir();
            ValidarUnicos(conexion, socio, idPropio: null);

            socio.Id = Database.NuevoId();
            using var cmd = Database.Comando(conexion, @"
INSERT INTO socios (id, dni, nombres, apellido, fecha_nacimiento, telefono, contacto_emergencia_nombre,
                    contacto_emergencia_telefono, actividad, fecha_vencimiento, arancel, fecha_alta,
                    updated_at, deleted, sync_pendiente)
VALUES ($id, $dni, $nombres, $apellido, $nac, $tel, $cen, $cet, $act, $venc, $arancel, $alta, $upd, 0, 1)",
                Parametros(socio));
            cmd.ExecuteNonQuery();
        }

        // Si cambió el DNI, también se actualiza en los pagos y accesos de ese socio
        // para que no pierda su historial.
        public void Update(string dniOriginal, Socio socio)
        {
            using var conexion = Database.Abrir();
            var actual = BuscarId(conexion, dniOriginal)
                         ?? throw new InvalidOperationException($"No existe un socio con DNI {dniOriginal}.");
            socio.Id = actual;
            ValidarUnicos(conexion, socio, idPropio: actual);

            using var tx = conexion.BeginTransaction();

            using (var cmd = Database.Comando(conexion, @"
UPDATE socios SET dni = $dni, nombres = $nombres, apellido = $apellido, fecha_nacimiento = $nac,
       telefono = $tel, contacto_emergencia_nombre = $cen, contacto_emergencia_telefono = $cet,
       actividad = $act, fecha_vencimiento = $venc, arancel = $arancel,
       updated_at = $upd, sync_pendiente = 1
WHERE id = $id", Parametros(socio)))
            {
                cmd.Transaction = tx;
                cmd.ExecuteNonQuery();
            }

            if (!string.Equals(dniOriginal, socio.Dni, StringComparison.Ordinal))
            {
                foreach (var tabla in new[] { "pagos", "accesos" })
                {
                    using var cmd = Database.Comando(conexion,
                        $"UPDATE {tabla} SET socio_dni = $nuevo, updated_at = $upd, sync_pendiente = 1 WHERE socio_dni = $viejo",
                        ("$nuevo", socio.Dni), ("$viejo", dniOriginal), ("$upd", Database.AhoraUtc()));
                    cmd.Transaction = tx;
                    cmd.ExecuteNonQuery();
                }
            }

            tx.Commit();
        }

        public void UpdateVencimiento(string dni, DateTime nuevaFechaVencimiento, string arancel)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion, @"
UPDATE socios SET fecha_vencimiento = $venc, arancel = $arancel, updated_at = $upd, sync_pendiente = 1
WHERE deleted = 0 AND dni = $dni",
                ("$venc", Database.Fecha(nuevaFechaVencimiento)), ("$arancel", arancel),
                ("$upd", Database.AhoraUtc()), ("$dni", dni));
            cmd.ExecuteNonQuery();
        }

        public void Delete(string dni)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                "UPDATE socios SET deleted = 1, updated_at = $upd, sync_pendiente = 1 WHERE deleted = 0 AND dni = $dni",
                ("$upd", Database.AhoraUtc()), ("$dni", dni));
            cmd.ExecuteNonQuery();
        }

        private static void ValidarUnicos(SqliteConnection conexion, Socio socio, string? idPropio)
        {
            using var cmd = Database.Comando(conexion,
                "SELECT nombres || ' ' || apellido FROM socios WHERE deleted = 0 AND dni = $dni AND ($id IS NULL OR id <> $id) LIMIT 1",
                ("$dni", socio.Dni), ("$id", idPropio));
            if (cmd.ExecuteScalar() is string otro)
                throw new InvalidOperationException($"Ya existe un socio con el DNI {socio.Dni} ({otro.Trim()}).");
        }

        private static string? BuscarId(SqliteConnection conexion, string dni)
        {
            using var cmd = Database.Comando(conexion, "SELECT id FROM socios WHERE deleted = 0 AND dni = $dni LIMIT 1", ("$dni", dni));
            return cmd.ExecuteScalar() as string;
        }

        private static (string, object?)[] Parametros(Socio s) => new (string, object?)[]
        {
            ("$id", s.Id),
            ("$dni", s.Dni),
            ("$nombres", s.Nombres),
            ("$apellido", s.Apellido),
            ("$nac", Database.Fecha(s.FechaNacimiento)),
            ("$tel", s.Telefono),
            ("$cen", s.ContactoEmergenciaNombre),
            ("$cet", s.ContactoEmergenciaTelefono),
            ("$act", s.Actividad),
            ("$venc", Database.Fecha(s.FechaVencimiento)),
            ("$arancel", s.Arancel),
            ("$alta", Database.Fecha(s.FechaAlta)),
            ("$upd", Database.AhoraUtc()),
        };

        private static List<Socio> Leer(SqliteCommand cmd)
        {
            var lista = new List<Socio>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                lista.Add(new Socio
                {
                    Id = Database.LeerTexto(r, "id"),
                    Dni = Database.LeerTexto(r, "dni") ?? "",
                    Nombres = Database.LeerTexto(r, "nombres") ?? "",
                    Apellido = Database.LeerTexto(r, "apellido") ?? "",
                    FechaNacimiento = Database.LeerFecha(r, "fecha_nacimiento"),
                    Telefono = Database.LeerTexto(r, "telefono"),
                    ContactoEmergenciaNombre = Database.LeerTexto(r, "contacto_emergencia_nombre"),
                    ContactoEmergenciaTelefono = Database.LeerTexto(r, "contacto_emergencia_telefono"),
                    Actividad = Database.LeerTexto(r, "actividad"),
                    FechaVencimiento = Database.LeerFecha(r, "fecha_vencimiento"),
                    Arancel = Database.LeerTexto(r, "arancel"),
                    FechaAlta = Database.LeerFecha(r, "fecha_alta"),
                });
            }
            return lista;
        }
    }
}
