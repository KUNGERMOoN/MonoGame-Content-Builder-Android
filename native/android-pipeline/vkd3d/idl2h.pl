#!/usr/bin/perl -w
# MonoGame - Copyright (C) MonoGame Foundation, Inc
# This file is subject to the terms and conditions defined in
# file 'LICENSE.txt', which is part of this source code package.
#
# Minimal replacement for Wine's widl, good enough for the vkd3d headers that
# vkd3d-shader itself includes (vkd3d_d3dx9shader.idl, vkd3d_d3dcommon.idl).
# Those files are plain C typedefs plus a couple of COM interfaces that the
# shader compiler never calls, so:
#   import "x.h";          -> #include "x.h"
#   #include "x.idl"       -> dropped (only used for IUnknown)
#   cpp_quote("...")       -> the quoted text
#   [attributes]           -> dropped
#   interface X ... { }    -> typedef struct X X;  (opaque)
# Everything else is copied verbatim.
#
# Usage: perl idl2h.pl input.idl > output.h

use strict;

my ($in) = @ARGV;
open(my $fh, '<', $in) or die "Can't open $in: $!";
local $/;
my $src = <$fh>;
close($fh);

# Strip comments.
$src =~ s{/\*.*?\*/}{}gs;
$src =~ s{//[^\n]*}{}g;

my $guard = uc($in);
$guard =~ s{.*[/\\]}{};
$guard =~ s/\W/_/g;
$guard = "__MG_${guard}_H";

my $out = "/* Generated from " . ($in =~ s{.*[/\\]}{}r) . " by idl2h.pl - do not edit. */\n";
$out .= "#ifndef $guard\n#define $guard\n\n";

# Attribute blocks: '[' at the start of a line up to the matching ']'.
$src =~ s/^\s*\[[^\]]*\]\s*$//gm;

# Interfaces (with body).
$src =~ s/\binterface\s+(\w+)\s*(?::\s*\w+)?\s*\{.*?\}\s*;?/typedef struct $1 $1;/gs;
# Forward declarations.
$src =~ s/\binterface\s+(\w+)\s*;/typedef struct $1 $1;/g;

$src =~ s/^\s*import\s+"([^"]+)"\s*;/#include "$1"/gm;
$src =~ s/^\s*#\s*include\s+"[^"]+\.idl"\s*$//gm;
$src =~ s/cpp_quote\("((?:[^"\\]|\\.)*)"\)/my $s = $1; $s =~ s{\\"}{"}g; $s/ge;

# Remove interfaces that may now be declared twice.
my %seen;
$src = join("\n", grep { !(/^typedef struct (\w+) \1;$/ && $seen{$1}++) } split(/\n/, $src));

$out .= $src;
$out .= "\n\n#endif /* $guard */\n";
print $out;
