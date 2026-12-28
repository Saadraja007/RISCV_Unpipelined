# Definitional proc to organize widgets for parameters.
proc init_gui { IPINST } {
  ipgui::add_param $IPINST -name "Component_Name"
  #Adding Page
  ipgui::add_page $IPINST -name "Page 0"


}

proc update_PARAM_VALUE.RAM_WIDTH { PARAM_VALUE.RAM_WIDTH } {
	# Procedure called to update RAM_WIDTH when any of the dependent parameters in the arguments change
}

proc validate_PARAM_VALUE.RAM_WIDTH { PARAM_VALUE.RAM_WIDTH } {
	# Procedure called to validate RAM_WIDTH
	return true
}

proc update_PARAM_VALUE.addr_bits { PARAM_VALUE.addr_bits } {
	# Procedure called to update addr_bits when any of the dependent parameters in the arguments change
}

proc validate_PARAM_VALUE.addr_bits { PARAM_VALUE.addr_bits } {
	# Procedure called to validate addr_bits
	return true
}

proc update_PARAM_VALUE.opcode { PARAM_VALUE.opcode } {
	# Procedure called to update opcode when any of the dependent parameters in the arguments change
}

proc validate_PARAM_VALUE.opcode { PARAM_VALUE.opcode } {
	# Procedure called to validate opcode
	return true
}


proc update_MODELPARAM_VALUE.RAM_WIDTH { MODELPARAM_VALUE.RAM_WIDTH PARAM_VALUE.RAM_WIDTH } {
	# Procedure called to set VHDL generic/Verilog parameter value(s) based on TCL parameter value
	set_property value [get_property value ${PARAM_VALUE.RAM_WIDTH}] ${MODELPARAM_VALUE.RAM_WIDTH}
}

proc update_MODELPARAM_VALUE.opcode { MODELPARAM_VALUE.opcode PARAM_VALUE.opcode } {
	# Procedure called to set VHDL generic/Verilog parameter value(s) based on TCL parameter value
	set_property value [get_property value ${PARAM_VALUE.opcode}] ${MODELPARAM_VALUE.opcode}
}

proc update_MODELPARAM_VALUE.addr_bits { MODELPARAM_VALUE.addr_bits PARAM_VALUE.addr_bits } {
	# Procedure called to set VHDL generic/Verilog parameter value(s) based on TCL parameter value
	set_property value [get_property value ${PARAM_VALUE.addr_bits}] ${MODELPARAM_VALUE.addr_bits}
}

