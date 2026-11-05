using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;

namespace AppGym
{
    public class PagoService
    {
        private const string Select =
            "SELECT id, socio_dni, socio_nombre, arancel, monto, fecha_pago, fecha_vencimiento_nueva, transferencia FROM pagos WHERE deleted = 0";

        public void Registrar(Pago pago)
        {
            pago.Id = Database.NuevoId();

            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion, @"
INSERT INTO pagos (id, socio_dni, socio_nombre, arancel, monto, fecha_pago, fecha_vencimiento_nueva,
                   transferencia, updated_at, deleted, sync_pendiente)
VALUES ($id, $dni, $nombre, $arancel, $monto, $fecha, $venc, $transf, $upd, 0, 1)",
                ("$id", pago.Id),
                ("$dni", pago.SocioDni),
                ("$nombre", pago.SocioNombre),
                ("$arancel", pago.Arancel),
                ("$monto", Database.Monto(pago.Monto)),
                ("$fecha", Database.FechaHora(pago.FechaPago)),
                ("$venc", Database.Fecha(pago.FechaVencimientoNueva)),
                ("$transf", pago.Transferencia ? 1 : 0),
                ("$upd", Database.AhoraUtc()));
            cmd.ExecuteNonQuery();
        }

        public List<Pago> GetHistorialPorDni(string dni)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"{Select} AND socio_dni = $dni ORDER BY fecha_pago DESC, id DESC", ("$dni", dni));
            return Leer(cmd);
        }

        public List<Pago> GetDesde(DateTime desde)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"{Select} AND fecha_pago >= $desde ORDER BY fecha_pago DESC, id DESC",
                ("$desde", Database.FechaHora(desde.Date)));
            return Leer(cmd);
        }

        public List<Pago> GetPorDia(DateTime dia)
        {
            using var conexion = Database.Abrir();
            using var cmd = Database.Comando(conexion,
                $"{Select} AND fecha_pago >= $desde AND fecha_pago < $hasta ORDER BY fecha_pago DESC, id DESC",
                ("$desde", Database.FechaHora(dia.Date)),
                ("$hasta", Database.FechaHora(dia.Date.AddDays(1))));
            return Leer(cmd);
        }

        private static List<Pago> Leer(SqliteCommand cmd)
        {
            var lista = new List<Pago>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                lista.Add(new Pago
                {
                    Id = Database.LeerTexto(r, "id"),
                    SocioDni = Database.LeerTexto(r, "socio_dni") ?? "",
                    SocioNombre = Database.LeerTexto(r, "socio_nombre") ?? "",
                    Arancel = Database.LeerTexto(r, "arancel") ?? "",
                    Monto = Database.LeerMonto(r, "monto"),
                    FechaPago = Database.LeerFecha(r, "fecha_pago") ?? DateTime.MinValue,
                    FechaVencimientoNueva = Database.LeerFecha(r, "fecha_vencimiento_nueva"),
                    Transferencia = Database.LeerBool(r, "transferencia"),
                });
            }
            return lista;
        }
    }
}
