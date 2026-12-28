`timescale 1ns / 1ps
//////////////////////////////////////////////////////////////////////////////////
// Company: 
// Engineer: 
// 
// Create Date: 11/23/2026 07:27:11 PM
// Design Name: 
// Module Name: regfile_ip
// Project Name: 
// Target Devices: 
// Tool Versions: 
// Description: 
// 
// Dependencies: 
// 
// Revision:
// Revision 0.01 - File Created
// Additional Comments:
// 
//////////////////////////////////////////////////////////////////////////////////

module regfile_ip(
input logic 			clk,
input logic 			reset,
input logic 			write,
input logic 	[4:0] 	address,
input logic 	[4:0] 	addr1,
input logic 	[4:0] 	addr2,
input logic 	[31:0]	data_in,
output logic 	[31:0] 	data_out1,
output logic 	[31:0] 	data_out2 );

parameter RAM_WIDTH         = 32;
parameter RAM_ADDR_BITS     = 31;
logic [RAM_WIDTH-1 :0] reg_out [0:RAM_ADDR_BITS];
// mux1
always_comb begin
	data_out1 = reg_out[addr1];
end

//mux2
always_comb begin
	data_out2 = reg_out[addr2];
end
////////////////////////////////////////////////////////
// register
integer i;
always_ff@(posedge clk) begin
	if(reset) begin
		for(i=0;i<RAM_ADDR_BITS+1;i++)
			reg_out[i] <= 0;
	end
	else if (write && (address != 5'd0)) begin
		reg_out[address] <= data_in;
	end
end
endmodule
