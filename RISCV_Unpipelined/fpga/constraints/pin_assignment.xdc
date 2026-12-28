# Zybo Pin Constraints for OCM Test Signals & GPIO

# Status LED - m00_axi_txn_done_0 (Mapped to Zybo LD0)
set_property PACKAGE_PIN M14 [get_ports m00_axi_txn_done_0]
set_property IOSTANDARD LVCMOS33 [get_ports m00_axi_txn_done_0]

# Status LED - m00_axi_error_0 (Mapped to Zybo LD1)
set_property PACKAGE_PIN M15 [get_ports m00_axi_error_0]
set_property IOSTANDARD LVCMOS33 [get_ports m00_axi_error_0]

# GPIO Output - gpio_io_o (Mapped to Zybo LD2)
# Corrected mapping for AXI GPIO output connected to Zybo LD2
set_property PACKAGE_PIN G14 [get_ports {gpio_io_o_0[0]}]
set_property IOSTANDARD LVCMOS33 [get_ports {gpio_io_o_0[0]}]