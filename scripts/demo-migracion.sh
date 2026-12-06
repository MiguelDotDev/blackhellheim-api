#!/usr/bin/env bash
# HU-43: aplica y revierte la migración AgregarResenas sobre un SQL Server desechable creado aquí.
# No lee .env ni la cadena del entorno: no puede apuntar a otra base. PAUSA=1 espera Enter entre pasos.
set -euo pipefail

raiz="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$raiz"
imagen="mcr.microsoft.com/mssql/server:2022-latest"
contenedor="bhh-demo-migracion-$$"
base="BhhDemoMigracion"
clave="Aa1!$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')"
salida="$(mktemp -d)"
limpiar() { docker rm -f -v "$contenedor" >/dev/null 2>&1 || true; rm -rf "$salida"; }
trap limpiar EXIT

sqlcmd() { docker exec -i -e SQLCMDPASSWORD="$clave" "$contenedor" /opt/mssql-tools18/bin/sqlcmd -C -b -f 65001 -W -S localhost -U sa "$@"; }
ejecutar() { sqlcmd -d "$base" < "scripts/migracion/$1.sql"; }
estado() { ejecutar estado | tee "$salida/$1"; }
tablas() { sed -n '/^-- Tablas/,$p' "$salida/$1" | grep -v '\[Resenas\]\|^\[respaldo\]' | grep '^\['; }
iguales() { diff <(tablas "$1") <(tablas "$2") && echo "OK: las demás tablas son idénticas ($1 vs $2)."; }
paso() { echo; echo "=== $* ==="; if [[ "${PAUSA:-}" == 1 ]]; then read -rp "[Enter]"; fi; }
migrar() {
  echo "\$ dotnet ef database update $1 -p src/Infraestructura -s src/Infraestructura --no-build"
  dotnet ef database update "$1" -p src/Infraestructura -s src/Infraestructura --no-build
}

docker run -d --name "$contenedor" -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD="$clave" -p 127.0.0.1::1433 "$imagen" >/dev/null
puerto="$(docker port "$contenedor" 1433/tcp | head -1 | sed 's/.*://')"
export ConnectionStrings__BlackHellHeim="Server=127.0.0.1,$puerto;Database=$base;User Id=sa;Password=$clave;Encrypt=True;TrustServerCertificate=True"
echo "Contenedor desechable $contenedor en 127.0.0.1:$puerto"
for _ in $(seq 1 60); do sqlcmd -Q 'SELECT 1' >/dev/null 2>&1 && break; sleep 2; done
sqlcmd -Q 'SELECT 1' >/dev/null

dotnet tool restore >/dev/null
dotnet build src/Infraestructura -v quiet --nologo

paso "1. Esquema previo y datos de prueba"
migrar AgregarListaDeseos
ejecutar sembrar
estado 1-antes

paso "2. Aplicar AgregarResenas"
migrar AgregarResenas
estado 2-aplicada
iguales 1-antes 2-aplicada

paso "3. Escribir reseñas y respaldarlas"
ejecutar resenas
estado 3-con-resenas
ejecutar respaldar

paso "4. Revertir AgregarResenas"
migrar AgregarListaDeseos
estado 4-revertida
iguales 1-antes 4-revertida

paso "5. Volver a aplicar y restaurar las reseñas"
migrar AgregarResenas
ejecutar restaurar
estado 5-restaurada
iguales 1-antes 5-restaurada
diff <(grep '\[Resenas\]' "$salida/3-con-resenas" | grep '^\[dbo\]') <(grep '^\[dbo\]\.\[Resenas\]' "$salida/5-restaurada")
echo "OK: las reseñas restauradas son idénticas a las de antes de revertir."
