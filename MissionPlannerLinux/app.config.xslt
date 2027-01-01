<?xml version="1.0" encoding="utf-8"?>
<!-- The Windows program's settings, without what is of no use here: where its updates are, since this program is
not updated by itself, .NET Framework's own parts, and a log file beside the program. The messages go to standard
output. -->
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
  <xsl:template match="@*|node()">
    <xsl:copy><xsl:apply-templates select="@*|node()"/></xsl:copy>
  </xsl:template>
  <xsl:template match="/configuration/startup|/configuration/runtime|/configuration/system.diagnostics"/>
  <xsl:template match="appSettings/add[contains(@key, 'UpdateLocation')]"/>
  <xsl:template match="appender[@name != 'Console']|appender-ref[@ref != 'Console']"/>
</xsl:stylesheet>
