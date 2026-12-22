# Calendario Tributario

Muestra el próximo vencimiento pendiente de la empresa activa. La ficha indica si vence hoy, mañana o en cuántos días. Al pasar el cursor, ves hasta cinco próximos vencimientos de esa empresa.

## Empresas y vencimientos

1. Agrega **Calendario Tributario** a una barra y haz clic en la ficha para abrir el calendario.
2. Pulsa **+ Empresa**, escribe un alias y el NIT en el formato indicado por el formulario. Desk Bars conserva solo los dos últimos dígitos del NIT sin el dígito de verificación.
3. Selecciona las obligaciones nacionales y, si corresponde, las de municipios o departamentos. Define la anticipación de los recordatorios para la empresa y pulsa **Guardar empresa**.
4. Usa **Próximos** para revisar los vencimientos pendientes y **Historial** para consultar los que marcaste como cumplidos.

## Recordatorios

En la **Biblioteca de widgets**, el engranaje permite ajustar la hora de **Recordatorio** y **Sincronizar calendarios cada**. La hora inicial es 08:00 y el intervalo de sincronización es de 5 minutos. Puedes elegir un intervalo entre 1 y 60 minutos. Los avisos incluyen vencimientos de las empresas con obligaciones elegibles, aunque la ficha resuma solo la empresa activa. Desde el aviso puedes elegir **Ver calendario** o **Recordar en 1 hora**.

## Calendarios y respaldo

En **Calendarios** puedes consultar los archivos incluidos e importar un CSV. Usa el ejemplo de **Formato CSV** del panel y conserva las siete columnas.

```text
codigo,calendario,obligacion,periodo,fecha,ultimo_digito,seccion
```

El campo `fecha` usa `AAAA-MM-DD`. Para registros municipales, `codigo` conserva los cinco dígitos de DIVIPOLA. La columna `seccion` es obligatoria. Las fechas que muestra el widget proceden del contenido de los calendarios habilitados.

| Ubicación bajo `%LOCALAPPDATA%\DeskBars` | Qué guarda |
| --- | --- |
| `Editor\` | Perfil de WebView2 con empresas, elecciones e historial. |
| `data\CalendarioTributario\` | CSV importados por el usuario. |
| `calendario-tributario-agenda.json` | Agenda derivada que lee la ficha. |

**Identificador** `co.calendario-tributario` · [Código fuente](../../CalendarioTributario.cs)
