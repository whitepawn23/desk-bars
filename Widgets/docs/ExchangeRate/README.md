# Tasa de cambio

Muestra cuántas unidades de la moneda de cotización equivalen a una unidad de la moneda base. Cuando dispone de datos comparables, agrega la variación porcentual y un gráfico de los últimos siete días.

## Configuración

1. Selecciona una barra y abre **Widgets**.
2. En **Tasa de cambio**, pulsa **Agregar par** y elige **Moneda base** y **Moneda de cotización**. Puedes agregar más de un par a la misma barra.
3. En la **Biblioteca de widgets**, usa el engranaje para cambiar **Actualizar cada**. El intervalo inicial es de 1 hora.

## Fuentes y disponibilidad

Para USD/COP, consulta la TRM vigente de la Superintendencia Financiera de Colombia mediante el portal de datos abiertos. Para los demás pares, consulta tasas de referencia de Frankfurter. Si ambas monedas son iguales, el resultado es 1 y se calcula localmente. Si la consulta falla, puede conservar el último resultado de ese par. Cuando no hay un resultado disponible, muestra `—`.

**Identificador** `usd-cop` · [Código fuente](../../ExchangeRate.cs)
