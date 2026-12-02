using System;

namespace Jondo.ModApi;

public sealed class UnsupportedCatalogItemException : Exception
{
	public UnsupportedCatalogItemException(string message)
		: base(message)
	{
	}
}
